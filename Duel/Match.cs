using System;
using FlatBuffers;

namespace Duel
{
	/// <summary>
	/// Prédiction de balle d'un match, au format attendu par RLBot v4 (6 s, 60 Hz), calculée avec
	/// RocketGPU CPU dans une arène sans voiture — comme celle de RLBot, qui ignore les voitures.
	///
	/// <para><b>Anneau glissant.</b> Recalculer 720 ticks à chaque tick coûterait ~1 à 2 ms par match.
	/// Or tant qu'aucune voiture ne touche la balle, la trajectoire réelle suit exactement la prédiction
	/// (même moteur, même géométrie) : il suffit alors de faire glisser l'anneau d'un tick et de simuler
	/// UN tick de plus au bout. On ne recalcule tout que quand l'état réel s'écarte de la prédiction
	/// (contact, engagement, téléportation).</para>
	/// </summary>
	public sealed class PredictionRing : IDisposable
	{
		public const int Ticks = 720;   // 6 s à 120 Hz

		// Au-delà, l'état réel n'est plus celui prédit : on recalcule. Larges devant le bruit
		// flottant CPU/CUDA, étroits devant n'importe quel contact.
		private const float PosTol = 0.5f, VelTol = 0.5f, AngTol = 0.01f;

		private IntPtr _arena;
		private readonly PredictionNative.RSBallState[] _buf = new PredictionNative.RSBallState[Ticks];
		private int _head;
		private bool _valid;

		public long Recomputes;
		public long Advances;

		public PredictionRing()
		{
			_arena = PredictionNative.ArenaCreate(120f);
			if (_arena == IntPtr.Zero)
				throw new InvalidOperationException("RocketGPUC : impossible de créer l'arène de prédiction.");
		}

		/// <summary>État prédit au tick <c>now + 1 + k</c>.</summary>
		public ref readonly PredictionNative.RSBallState this[int k] => ref _buf[(_head + k) % Ticks];

		/// <summary>Balle immobile pendant l'engagement : la prédiction de RLBot est alors une balle
		/// figée au centre. Invalide l'anneau pour forcer un vrai calcul au premier contact.</summary>
		public void FillStatic(in RGBBall ball)
		{
			var s = new PredictionNative.RSBallState { Pos = ball.Pos };
			Array.Fill(_buf, s);
			_head = 0;
			_valid = false;
		}

		/// <summary>À appeler une fois par tick avec l'état RÉEL de la balle au tick courant.</summary>
		public void Update(in RGBBall ball)
		{
			if (_valid && Close(_buf[_head], ball))
			{
				// _buf[_head] décrivait le tick courant : il devient le dernier de l'anneau.
				int slot = _head;
				_head = (_head + 1) % Ticks;
				PredictionNative.ArenaStep(_arena, 1);
				PredictionNative.BallGetState(_arena, out _buf[slot]);
				Advances++;
				return;
			}

			var seed = new PredictionNative.RSBallState { Pos = ball.Pos, Vel = ball.Vel, AngVel = ball.AngVel };
			PredictionNative.BallSetState(_arena, in seed);
			for (int k = 0; k < Ticks; k++)
			{
				PredictionNative.ArenaStep(_arena, 1);
				PredictionNative.BallGetState(_arena, out _buf[k]);
			}
			_head = 0;
			_valid = true;
			Recomputes++;
		}

		private static bool Close(in PredictionNative.RSBallState p, in RGBBall b)
			=> Near(p.Pos, b.Pos, PosTol) && Near(p.Vel, b.Vel, VelTol) && Near(p.AngVel, b.AngVel, AngTol);

		private static bool Near(in RGBVec3 a, in RGBVec3 b, float tol)
			=> MathF.Abs(a.X - b.X) <= tol && MathF.Abs(a.Y - b.Y) <= tol && MathF.Abs(a.Z - b.Z) <= tol;

		public void Dispose()
		{
			if (_arena != IntPtr.Zero)
			{
				PredictionNative.ArenaDestroy(_arena);
				_arena = IntPtr.Zero;
			}
		}
	}

	public enum MatchEvent { None, Goal, End }

	/// <summary>Paramètres communs à tous les matchs.</summary>
	public sealed class MatchRules
	{
		public int TeamSize = 2;
		public float Duration = 300f;
		public bool Overtime;
		public float MaxOvertime = 120f;
		public int CountdownTicks = 360;
		public string BotName = "MyBot";
		public int[] PadOrder;          // index RLBot -> index RocketGPU
		public float[] PadRespawn;      // index RLBot -> durée de réapparition (s)
		public int[] PadBigRg;          // index RocketGPU -> gros pad (contrôle de cohérence)
		public byte[] FieldInfo;        // flatbuffer FieldInfo, partagé
		public RGBVec3[] PadPosRlbot;   // positions des pads, ordre RLBot (observation de Necto)
		public bool[] PadBigRlbot;      // gros pads, ordre RLBot
	}

	/// <summary>
	/// Un match entre deux versions, dans une env du BatchSim. Rejoue le déroulé de RLBot vu par un
	/// bot : compte à rebours (round inactif), pause d'engagement jusqu'au premier contact, horloge
	/// qui ne tourne qu'ensuite, but → nouvel engagement, fin au temps (prolongation optionnelle,
	/// but en or). Le replay après un but est sauté.
	/// </summary>
	public sealed class Match : IDisposable
	{
		public int Id { get; }
		public int PairId { get; }
		public int Env { get; }
		public bool OldIsBlue { get; }
		public ulong KickoffSeed { get; }

		private readonly MatchRules _rules;
		private readonly BotSide _old, _new;
		/// <summary>Adversaire Necto à la place de l'ancienne version (--necto-model), sinon null.</summary>
		private readonly NectoSide _necto;
		private readonly int _n;
		private readonly string[] _names;
		private readonly int[] _teams;

		private int _tick;
		private int _ticksSinceReset;
		private int _kickoffs;
		private bool _roundActive, _kickoffPause = true, _overtime, _ended;
		private float _timeRemaining, _overtimeElapsed;
		private readonly int[] _score = new int[2];

		private readonly ulong[] _prevTouch;
		private bool _touchPrimed;
		private bool _touchedSinceReset;
		private Packets.TouchInfo _touch;

		private readonly PredictionRing _prediction = new();
		private readonly FlatBufferBuilder _packetBuilder = new(16 * 1024);
		private readonly FlatBufferBuilder _predBuilder = new(64 * 1024);
		private readonly RGBPad[] _padsRlbot;

		public BotSide Old => _old;
		public NectoSide Necto => _necto;
		public BotSide New => _new;
		public int GoalsOld => _score[OldIsBlue ? 0 : 1];
		public int GoalsNew => _score[OldIsBlue ? 1 : 0];
		public bool WentToOvertime => _overtime;
		public float SimSeconds => _tick / 120f;
		public long PredictionRecomputes => _prediction.Recomputes;
		public int Kickoffs => _kickoffs;

		public Match(int id, int pairId, int env, bool oldIsBlue, ulong kickoffSeed,
			BotVersion oldVersion, BotVersion newVersion, MatchRules rules)
		{
			Id = id; PairId = pairId; Env = env; OldIsBlue = oldIsBlue; KickoffSeed = kickoffSeed;
			_rules = rules;
			int k = rules.TeamSize;
			_n = 2 * k;
			_teams = new int[_n];
			for (int i = 0; i < _n; i++) _teams[i] = i < k ? 0 : 1;

			int[] blue = new int[k], orange = new int[k];
			for (int i = 0; i < k; i++) { blue[i] = i; orange[i] = k + i; }
			int[] oldCars = oldIsBlue ? blue : orange;
			// oldVersion null : l'adversaire est Necto (même place que l'ancienne version).
			if (oldVersion != null)
				_old = new BotSide(oldVersion, oldCars, oldIsBlue ? 0 : 1, rules.BotName, id);
			else
				_necto = new NectoSide(oldCars, oldIsBlue ? 0 : 1, _n, _teams);
			_new = new BotSide(newVersion, oldIsBlue ? orange : blue, oldIsBlue ? 1 : 0, rules.BotName, id);

			_names = new string[_n];
			for (int i = 0; i < k; i++)
			{
				string name = i == 0 ? rules.BotName : $"{rules.BotName} ({i + 1})";
				string necto = i == 0 ? "Necto" : $"Necto ({i + 1})";
				_names[blue[i]] = _necto != null && oldIsBlue ? necto : name;
				_names[orange[i]] = _necto != null && !oldIsBlue ? necto : name;
			}

			_prevTouch = new ulong[_n];
			_padsRlbot = new RGBPad[rules.PadOrder.Length];
			_timeRemaining = rules.Duration;
		}

		/// <summary>Le banc vient d'envoyer un engagement pour cette env.</summary>
		public void OnKickoffReset()
		{
			_ticksSinceReset = 0;
			_roundActive = false;
			_kickoffPause = true;
			_touchedSinceReset = false;
			_kickoffs++;
		}

		/// <summary>Graine des positions du n-ième engagement : identique pour les deux matchs d'une
		/// paire tant que leurs buts tombent dans le même ordre.</summary>
		public ulong NextKickoffSeed() => Mix(KickoffSeed + (ulong)_kickoffs) | 1UL;

		public static ulong Mix(ulong x)
		{
			x += 0x9E3779B97F4A7C15UL;
			x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
			x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
			return x ^ (x >> 31);
		}

		/// <summary>
		/// Un tick : lit l'état laissé par le dernier pas, fait jouer les bots et écrit leurs
		/// commandes dans <paramref name="controls"/>. Appelé en parallèle sur des matchs distincts.
		/// </summary>
		public unsafe MatchEvent Tick(ReadOnlySpan<RGBCar> cars, in RGBBall ball, in RGBEnv env,
			ReadOnlySpan<RGBPad> padsRg, RGBControls[] controls, int controlOffset)
		{
			for (int i = 0; i < _n; i++) controls[controlOffset + i] = default;
			if (_ended) return MatchEvent.End;

			_tick++;
			_ticksSinceReset++;
			float now = _tick / 120f;

			// --- but ---
			if (env.GoalScoredThisTick != 0 && _ticksSinceReset > 1)
			{
				int team = env.LastScoredTeam == 1 ? 1 : 0;
				_score[team]++;
				if (_overtime) { _ended = true; return MatchEvent.End; }
				return MatchEvent.Goal;
			}

			// --- contacts : un nouveau tick de contact sur une voiture = une touche RLBot ---
			for (int i = 0; i < _n; i++)
			{
				ulong t = cars[i].LatestTouchTick;
				if (_touchPrimed && t != _prevTouch[i] && t != ulong.MaxValue)
				{
					_touchedSinceReset = true;
					_touch = new Packets.TouchInfo
					{
						Valid = true, PlayerName = _names[i], GameSeconds = now,
						Location = cars[i].TouchLocation, Normal = cars[i].TouchNormal,
						Team = _teams[i], PlayerIndex = i,
					};
				}
				_prevTouch[i] = t;
			}
			_touchPrimed = true;

			// --- déroulé de la manche ---
			bool held = false;
			for (int i = 0; i < _n; i++) held |= cars[i].DrivingDisabled > 0;
			_roundActive = !held && _ticksSinceReset > 1;
			_kickoffPause = !_touchedSinceReset;

			if (_roundActive && !_kickoffPause)
			{
				if (_overtime)
				{
					_overtimeElapsed += 1f / 120f;
					if (_overtimeElapsed >= _rules.MaxOvertime) { _ended = true; return MatchEvent.End; }
				}
				else
				{
					_timeRemaining -= 1f / 120f;
					if (_timeRemaining <= 0f)
					{
						_timeRemaining = 0f;
						if (_rules.Overtime && _score[0] == _score[1]) _overtime = true;
						else { _ended = true; return MatchEvent.End; }
					}
				}
			}

			// --- prédiction ---
			if (_kickoffPause) _prediction.FillStatic(ball);
			else _prediction.Update(ball);

			// --- paquet ---
			for (int j = 0; j < _padsRlbot.Length; j++) _padsRlbot[j] = padsRg[_rules.PadOrder[j]];
			var game = new Packets.GameInfoView
			{
				SecondsElapsed = now,
				TimeRemaining = _timeRemaining,
				IsOvertime = _overtime,
				IsRoundActive = _roundActive,
				IsKickoffPause = _kickoffPause,
				IsMatchEnded = false,
				FrameNum = _tick,
				BlueScore = _score[0],
				OrangeScore = _score[1],
			};
			rlbot.flat.GameTickPacket packet = Packets.BuildPacket(_packetBuilder, cars, _names, _teams,
				ball, _touch, _padsRlbot, _rules.PadRespawn, game);
			ArraySegment<byte> pred = Packets.BuildPrediction(_predBuilder, _prediction, now, 360, 2);

			// --- bots : contexte natif posé sur CE thread, le temps des appels ---
			fixed (byte* f = _rules.FieldInfo)
			fixed (byte* p = pred.Array)
			{
				CoreStub.Set(f, _rules.FieldInfo.Length, p + pred.Offset, pred.Count);
				try
				{
					_old?.Tick(packet, controls, controlOffset);
					_new.Tick(packet, controls, controlOffset);
				}
				finally
				{
					CoreStub.Clear();
				}
			}
			// Necto : observation ici (état de CE tick), réseau et commandes après, pour tous les matchs
			// d'un coup (NectoBridge.Step).
			_necto?.Prepare(cars, ball, _padsRlbot, _rules.PadPosRlbot, _rules.PadBigRlbot, now,
				_kickoffPause && _roundActive);
			return MatchEvent.None;
		}

		public void Dispose()
		{
			_old?.Dispose();
			_new.Dispose();
			_prediction.Dispose();
		}
	}
}
