using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using RedUtils;
using RedUtils.Math;
using BallState = RLBotDotNet.GameState.BallState;
using CarState = RLBotDotNet.GameState.CarState;
using DesiredRotator = RLBotDotNet.GameState.DesiredRotator;
using DesiredVector3 = RLBotDotNet.GameState.DesiredVector3;
using PhysicsState = RLBotDotNet.GameState.PhysicsState;
using RLGameState = RLBotDotNet.GameState.GameState;

namespace ChainDash
{
	/// <summary>
	/// Rejoue les départs de Titan par state setting et chronomètre GoToBot sur la même cible.
	///
	/// <para><b>Mesure</b> (identique à celle de Titan dans extract_scenarios.py) : l'arrivée est
	/// l'instant où la voiture FRANCHIT le plan perpendiculaire à départ → cible passant par la
	/// cible, interpolé entre deux ticks. L'écart latéral au franchissement dit si la cible a
	/// vraiment été atteinte.</para>
	///
	/// <para><b>Départ du chrono</b> : au premier paquet où la voiture est vue à l'état demandé.
	/// Le state setting s'applique un tick plus tôt, et la voiture a déjà roulé sur son élan : on
	/// recule t0 de la distance parcourue / v0 (au plus 50 ms).</para>
	///
	/// <para>Balle et autres voitures sont garées loin de la trajectoire. Prévu pour un match à UNE
	/// voiture (les autres bots bougeraient). Sortie console <c>[GOTO]</c> et CSV dans
	/// <c>ChainDash/results/</c>.</para>
	/// </summary>
	internal sealed class ScenarioRunner
	{
		// ===== Réglages du banc =====
		/// <summary>Drive avec boost (comme Titan, qui a le même boost au départ).</summary>
		public static readonly bool UseBoost = true;
		/// <summary>Passages sur la liste complète (le jeu n'est pas parfaitement déterministe).</summary>
		public static readonly int Repeats = 2;
		/// <summary>Filtre : sous-chaînes d'id ou de catégorie ("jeu", "kickoff", "2875"…). Vide = tous.</summary>
		public static readonly string[] Only = { };
		/// <summary>Fichier de scénarios dans ChainDash/ : scenarios.json, scenarios_long.json avec
		/// <c>--long</c> (cibles repoussées jusqu'au supersonique, extend_scenarios.py) ou
		/// scenarios_moving.json avec <c>--moving</c> (départs lancés, generate_moving.py).</summary>
		public static string ScenarioFile = "scenarios.json";
		/// <summary>Mode manuel (<c>--manual</c>) : GoToBot ne fait AUCUN state setting. C'est
		/// state_setting_chaindash.py (racine du dépôt) qui place la voiture et écrit la cible dans
		/// <see cref="ManualFile"/> ; GoToBot attend que la voiture soit à la pose annoncée, puis roule
		/// vers la cible telle quelle et chronomètre.</summary>
		public static bool Manual = false;
		private const string ManualFile = "manual_target.json";
		/// <summary>Temps limite d'une course manuelle (pas de temps de référence).</summary>
		private const float ManualTimeout = 6f;

		private const float ApplyTimeout = 1.0f;
		private const int MaxApplyAttempts = 3;
		private const float CooldownTime = 0.4f;
		private const float BallRestZ = 93.15f;
		private const float CarRestZ = 17.01f;

		private enum Phase { Load, WaitRound, Send, WaitApply, Settle, Running, Cooldown, Done, WaitManual }

		private readonly GoToBot _bot;
		private Phase _phase = Phase.Load;
		private List<Scenario> _scenarios = new List<Scenario>();
		private string _resultsPath;
		private readonly List<Result> _results = new List<Result>();

		private int _index, _repeat, _attempts;
		private float _sentTime, _t0, _applyLatency, _cooldownUntil;
		private float _prevP, _prevTime;
		private Vec3 _prevLoc;
		/// <summary>Décalage au sol du scénario en cours : distance parcourue en roue libre pendant
		/// <see cref="Settle"/>. La cible et la mesure sont translatées d'autant, pour que la course
		/// parte avec la géométrie prévue (distance, angle cible/nez) et non avec une cible qui a
		/// glissé sur le côté pendant l'attente.</summary>
		private Vec3 _shift;
		private float _maxAbsLateral;
		private int _startBoost, _jumps;
		private bool _prevHasJumped;
		/// <summary>Trace tick par tick du scénario en cours (mode chaindash), écrite à la fin.</summary>
		private readonly List<string> _trace = new List<string>();
		private string _traceDir;
		private string _manualPath;
		private long _manualSeq = -1;
		private DateTime _manualStamp;

		public ScenarioRunner(GoToBot bot)
		{
			_bot = bot;
		}

		private Scenario Current => _scenarios[_index];

		public void Tick()
		{
			switch (_phase)
			{
				case Phase.Load: Load(); break;
				case Phase.WaitRound:
					if (Game.IsRoundActive) _phase = Phase.Send;
					break;
				case Phase.Send: Send(); break;
				case Phase.WaitApply: WaitApply(); break;
				case Phase.Settle: Settle(); break;
				case Phase.Running: Running(); break;
				case Phase.Cooldown:
					_bot.Target = null;
					if (Game.Time >= _cooldownUntil) Next();
					break;
				case Phase.Done:
					_bot.Target = null;
					break;
				case Phase.WaitManual:
					_bot.Target = null;
					PollManual();
					break;
			}
		}

		// ---------------------------------------------------------------- chargement

		private void Load()
		{
			string dir = ParamsIO.FindChainDashDir();
			if (dir == null)
			{
				Console.WriteLine("[GOTO] ChainDash/scenarios.json introuvable (cherché au-dessus de "
					+ AppContext.BaseDirectory + "). Lancer ChainDash/extract_scenarios.py. Le bot reste immobile.");
				_phase = Phase.Done;
				return;
			}

			if (Manual)
			{
				LoadManual(dir);
				return;
			}

			string file = Path.Combine(dir, ScenarioFile);
			if (!File.Exists(file))
			{
				Console.WriteLine($"[GOTO] {file} introuvable (lancer ChainDash/extend_scenarios.py). Le bot reste immobile.");
				_phase = Phase.Done;
				return;
			}
			List<Scenario> all = Scenario.Load(file);
			_scenarios = Only.Length == 0 ? all
				: all.FindAll(s => Only.Any(o => s.Id.Contains(o) || s.Category == o));
			if (_scenarios.Count == 0)
			{
				Console.WriteLine($"[GOTO] Aucun scénario (filtre : {string.Join(",", Only)}).");
				_phase = Phase.Done;
				return;
			}

			string resultsDir = Path.Combine(dir, "results");
			Directory.CreateDirectory(resultsDir);
			string tag = (GoToBot.UseChainDash ? "chaindash_" : "")
				+ (ScenarioFile == "scenarios_long.json" ? "long_" : ScenarioFile == "scenarios_moving.json" ? "moving_" : "");
			_resultsPath = Path.Combine(resultsDir, $"goto_{tag}{DateTime.Now:yyyyMMdd_HHmmss}.csv");
			if (GoToBot.UseChainDash)
				_traceDir = Path.Combine(resultsDir, $"trace_{DateTime.Now:yyyyMMdd_HHmmss}");
			File.WriteAllText(_resultsPath, Result.CsvHeader + Environment.NewLine);

			Console.WriteLine($"[GOTO] {_scenarios.Count} scénarios x{Repeats}, mode={(GoToBot.UseChainDash ? "chaindash" : "drive")}, boost={(UseBoost ? "oui" : "non")}, "
				+ $"résultats -> {_resultsPath}");
			_phase = Phase.WaitRound;
		}

		// ---------------------------------------------------------------- mode manuel

		private void LoadManual(string dir)
		{
			_manualPath = Path.Combine(dir, ManualFile);
			// Une cible laissée par une session précédente ne doit pas lancer de course au démarrage.
			if (File.Exists(_manualPath))
				_manualStamp = File.GetLastWriteTimeUtc(_manualPath);

			string resultsDir = Path.Combine(dir, "results");
			Directory.CreateDirectory(resultsDir);
			string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
			_resultsPath = Path.Combine(resultsDir, $"goto_{(GoToBot.UseChainDash ? "chaindash_" : "")}manuel_{stamp}.csv");
			if (GoToBot.UseChainDash)
				_traceDir = Path.Combine(resultsDir, $"trace_manuel_{stamp}");
			File.WriteAllText(_resultsPath, Result.CsvHeader + Environment.NewLine);

			Console.WriteLine($"[GOTO] mode MANUEL, mode={(GoToBot.UseChainDash ? "chaindash" : "drive")} : aucun state setting "
				+ $"ici. Lancer state_setting_chaindash.py et choisir un départ. Résultats -> {_resultsPath}");
			_phase = Phase.WaitManual;
		}

		/// <summary>Regarde si state_setting_chaindash.py a annoncé un nouveau départ.</summary>
		private void PollManual()
		{
			if (!File.Exists(_manualPath)) return;
			DateTime stamp = File.GetLastWriteTimeUtc(_manualPath);
			if (stamp == _manualStamp) return;

			Scenario sc;
			long seq;
			try
			{
				using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(_manualPath));
				JsonElement e = doc.RootElement;
				seq = e.GetProperty("seq").GetInt64();
				sc = new Scenario
				{
					Id = e.GetProperty("name").GetString(),
					Category = "manuel",
					StartLocation = V(e.GetProperty("location")),
					StartVelocity = V(e.GetProperty("velocity")),
					StartRotation = V(e.GetProperty("rotation")),
					StartBoost = e.GetProperty("boost").GetSingle(),
					Target = V(e.GetProperty("target")),
					RefTime = float.NaN, // pas de référence : colonnes titan_* à NaN dans le CSV
				};
			}
			catch (Exception ex) when (ex is IOException || ex is JsonException || ex is KeyNotFoundException
				|| ex is InvalidOperationException || ex is FormatException)
			{
				return; // fichier en cours d'écriture : on relira au tick suivant
			}
			_manualStamp = stamp;
			if (seq == _manualSeq) return;
			_manualSeq = seq;

			sc.ComputeChord();
			sc.Distance = sc.Length;
			sc.V0 = sc.StartVelocity.Flatten().Length();
			float bearing = MathF.Atan2(sc.Direction.y, sc.Direction.x) - sc.StartRotation.y;
			sc.AngleToTarget = MathF.Atan2(MathF.Sin(bearing), MathF.Cos(bearing)) * 180f / MathF.PI;

			_scenarios = new List<Scenario> { sc };
			_index = 0;
			_attempts = 0;
			_sentTime = Game.Time;
			_bot.Target = null;
			_phase = Phase.WaitApply;
		}

		private static Vec3 V(JsonElement a) => new Vec3(a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle());

		// ---------------------------------------------------------------- placement

		private void Send()
		{
			Scenario sc = Current;
			var state = new RLGameState();

			state.SetCarState(_bot.Index, new CarState(
				physicsState: new PhysicsState(
					location: D(sc.StartLocation),
					velocity: D(sc.StartVelocity),
					rotation: new DesiredRotator(sc.StartRotation.x, sc.StartRotation.y, sc.StartRotation.z),
					angularVelocity: D(sc.StartAngularVelocity)),
				jumped: false,
				doubleJumped: false,
				boost: sc.StartBoost));

			// Balle et autres voitures : aux places de parking les plus éloignées de la trajectoire.
			List<Vec3> spots = ParkingSpots(sc);
			state.BallState = new BallState(new PhysicsState(
				location: D(new Vec3(spots[0].x, spots[0].y, BallRestZ)),
				velocity: D(Vec3.Zero),
				angularVelocity: D(Vec3.Zero)));
			int spot = 1;
			for (int i = 0; i < Cars.Count; i++)
			{
				if (i == _bot.Index) continue;
				Vec3 p = spots[spot++ % spots.Count];
				state.SetCarState(i, new CarState(new PhysicsState(
					location: D(new Vec3(p.x, p.y, CarRestZ)),
					velocity: D(Vec3.Zero),
					rotation: new DesiredRotator(0, 0, 0),
					angularVelocity: D(Vec3.Zero))));
			}

			_bot.ApplyGameState(state);
			_bot.Target = null;
			_sentTime = Game.Time;
			_phase = Phase.WaitApply;
		}

		private static List<Vec3> ParkingSpots(Scenario sc)
		{
			var spots = new List<Vec3>
			{
				new Vec3(-3000, -4000, 0), new Vec3(3000, -4000, 0), new Vec3(-3000, 4000, 0), new Vec3(3000, 4000, 0),
				new Vec3(-3500, 0, 0), new Vec3(3500, 0, 0), new Vec3(0, -4300, 0), new Vec3(0, 4300, 0),
			};
			return spots.OrderByDescending(p => DistToSegment(p, sc.StartLocation, sc.Target)).ToList();
		}

		private static float DistToSegment(Vec3 p, Vec3 a, Vec3 b)
		{
			Vec3 ab = (b - a).Flatten();
			float t = Utils.Cap((p - a).Flatten().Dot(ab) / MathF.Max(ab.Dot(ab), 1f), 0f, 1f);
			return (a.Flatten() + ab * t - p.Flatten()).Length();
		}

		private static DesiredVector3 D(Vec3 v) => new DesiredVector3(v.x, v.y, v.z);

		/// <summary>Départ au sol (coups d'envoi, départs lancés) : on attend que la voiture soit posée.</summary>
		private static bool StartsOnGround(Scenario sc) => sc.StartLocation.z < 30f && MathF.Abs(sc.StartVelocity.z) < 50f;

		private const float SettleVz = 1f;
		private const int SettleTicksNeeded = 3;
		private const float SettleTimeout = 0.6f;
		private float _settleStart = -1f;
		private int _settleTicks;

		private void Settle()
		{
			Scenario sc = Current;
			Car me = _bot.Me;
			float now = Game.Time;
			_bot.Target = null;
			// Départ lancé : throttle tenu pendant l'attente, sinon la voiture ralentit en roue libre
			// (−525 uu/s²) avant le départ. Au-dessus de 1410 uu/s, le throttle ne fait que tenir la vitesse.
			_bot.HoldThrottle = sc.StartVelocity.Flatten().Length() > 300f;
			_settleTicks = me.IsGrounded && MathF.Abs(me.Velocity.z) < SettleVz ? _settleTicks + 1 : 0;
			if (_settleTicks < SettleTicksNeeded && now - _settleStart < SettleTimeout) return;

			// Pendant l'attente, la voiture a roulé tout droit sans viser la cible (jusqu'à ~1200 uu à
			// 2000 uu/s). Garder la cible d'origine la ferait passer de ±40° à ±100° du nez : le bot
			// partirait en virage serré et raterait son premier dash. On translate donc tout le
			// scénario (cible + mesure) de ce trajet, et le chrono part de maintenant.
			_shift = (me.Location - sc.StartLocation).Flatten();
			_t0 = now;
			_applyLatency = _settleStart - _sentTime;
			_prevP = sc.Progress(me.Location - _shift);
			_prevTime = now;
			_prevLoc = me.Location - _shift;
			_maxAbsLateral = 0f;
			_startBoost = me.Boost;
			_jumps = 0;
			_prevHasJumped = me.HasJumped;
			_bot.HoldThrottle = false;
			_bot.Target = sc.Target + _shift;
			_phase = Phase.Running;
			_trace.Clear();
			if (GoToBot.UseChainDash)
				GoToBot.TraceSink = line => _trace.Add(line);
		}

		private void WaitApply()
		{
			Scenario sc = Current;
			float now = Game.Time;
			if (now <= _sentTime) return;

			Car me = _bot.Me;
			float v0 = sc.StartVelocity.Length();
			bool atStart = me.Location.Dist(sc.StartLocation) < 40f + v0 * 0.05f
				&& (me.Velocity - sc.StartVelocity).Length() < 250f;

			// Mode manuel : pas d'attente au sol, la cible part telle qu'écrite dans le script.
			if (atStart && StartsOnGround(sc) && !Manual)
			{
				// Après le state setting, la voiture rebondit encore 20-25 ticks : on la laisse se poser
				// (sur son élan, sans commande) avant de démarrer, comme sur un vrai coup d'envoi.
				_settleStart = now;
				_settleTicks = 0;
				_bot.Target = null;
				_phase = Phase.Settle;
				return;
			}
			if (atStart)
			{
				// La voiture a déjà roulé depuis l'application : on recule t0 d'autant.
				float along = v0 > 200f ? (me.Location - sc.StartLocation).Dot(sc.StartVelocity / v0) : 0f;
				_t0 = now - Utils.Cap(along / MathF.Max(v0, 1f), 0f, 0.05f);
				_shift = Vec3.Zero;
				_applyLatency = now - _sentTime;
				_prevP = sc.Progress(me.Location);
				_prevTime = now;
				_prevLoc = me.Location;
				_maxAbsLateral = 0f;
				_startBoost = me.Boost;
				_jumps = 0;
				_prevHasJumped = me.HasJumped;
				_bot.Target = sc.Target;
				_phase = Phase.Running;
				_trace.Clear();
				if (GoToBot.UseChainDash)
					GoToBot.TraceSink = line => _trace.Add(line);
				return;
			}

			if (now - _sentTime > ApplyTimeout)
			{
				if (Manual)
				{
					Console.WriteLine($"[GOTO] {sc.Id} : la voiture n'a pas été vue à la pose annoncée (state setting "
						+ "pas appliqué, ou index de voiture différent dans le script ?). En attente du départ suivant.");
					_phase = Phase.WaitManual;
				}
				else if (++_attempts >= MaxApplyAttempts)
				{
					Console.WriteLine($"[GOTO] {sc.Id} : state setting jamais appliqué ({_attempts} essais) — le state "
						+ "setting est-il activé dans le match ? Scénario sauté.");
					Next();
				}
				else
				{
					_phase = Phase.Send;
				}
			}
		}

		// ---------------------------------------------------------------- mesure

		private void Running()
		{
			Scenario sc = Current;
			Car me = _bot.Me;
			float now = Game.Time;
			// Position ramenée dans le repère du scénario (voir _shift) : Progress/Lateral et le
			// franchissement restent mesurés sur la droite départ → cible d'origine.
			Vec3 loc = me.Location - _shift;
			float p = sc.Progress(loc);

			_maxAbsLateral = MathF.Max(_maxAbsLateral, MathF.Abs(sc.Lateral(loc)));
			if (me.HasJumped && !_prevHasJumped) _jumps++;
			_prevHasJumped = me.HasJumped;

			if (p >= sc.Length)
			{
				float a = p > _prevP ? Utils.Cap((sc.Length - _prevP) / (p - _prevP), 0f, 1f) : 1f;
				float tArrival = _prevTime + a * (now - _prevTime) - _t0;
				Vec3 crossing = _prevLoc + (loc - _prevLoc) * a;
				Finish(true, tArrival, sc.Lateral(crossing), me.Velocity.FlatLen());
				return;
			}

			float elapsed = now - _t0;
			if (elapsed > (Manual ? ManualTimeout : MathF.Max(sc.RefTime * 3f, sc.RefTime + 2f)))
			{
				Finish(false, elapsed, sc.Lateral(loc), me.Velocity.FlatLen());
				return;
			}

			_prevP = p;
			_prevTime = now;
			_prevLoc = loc;
			_bot.Target = sc.Target + _shift;
		}

		private void Finish(bool arrived, float time, float lateral, float speed)
		{
			Scenario sc = Current;
			var r = new Result
			{
				Sc = sc,
				Run = _repeat + 1,
				Arrived = arrived,
				Time = time,
				Lateral = lateral,
				MaxLateral = _maxAbsLateral,
				Speed = speed,
				BoostUsed = _startBoost - _bot.Me.Boost,
				Jumps = _jumps,
				Dashes = _bot.ChainDashes,
				Mode = GoToBot.UseChainDash ? "chaindash" : "drive",
				ApplyLatency = _applyLatency,
			};
			_results.Add(r);
			Console.WriteLine(Manual ? r.ManualLine() : r.ConsoleLine());
			GoToBot.TraceSink = null;
			if (_trace.Count > 0 && _traceDir != null)
			{
				try
				{
					Directory.CreateDirectory(_traceDir);
					File.WriteAllLines(Path.Combine(_traceDir, $"trace_{sc.Id}_run{_repeat + 1}.csv"),
						new[] { GoToBot.TraceHeader }.Concat(_trace));
				}
				catch (IOException ex) { Console.WriteLine($"[GOTO] écriture trace impossible : {ex.Message}"); }
				_trace.Clear();
			}
			try { File.AppendAllText(_resultsPath, r.CsvLine() + Environment.NewLine); }
			catch (IOException ex) { Console.WriteLine($"[GOTO] écriture CSV impossible : {ex.Message}"); }

			_bot.Target = null;
			_cooldownUntil = Game.Time + CooldownTime;
			_phase = Phase.Cooldown;
		}

		private void Next()
		{
			if (Manual)
			{
				_repeat++; // numéro de course : les traces ne s'écrasent pas si on rejoue le même départ
				_phase = Phase.WaitManual;
				return;
			}
			_attempts = 0;
			_index++;
			if (_index >= _scenarios.Count)
			{
				_index = 0;
				_repeat++;
				if (_repeat >= Repeats)
				{
					PrintSummary();
					_phase = Phase.Done;
					return;
				}
			}
			_phase = Phase.Send;
		}

		private void PrintSummary()
		{
			var sb = new StringBuilder();
			sb.AppendLine();
			sb.AppendLine("[GOTO] ===== BILAN (temps moyen par scénario ; écart > 0 = plus lent que Titan) =====");
			sb.AppendLine($"[GOTO] {"id",-18} {"cat",-7} {"titan",6} {"bot",6} {"écart",7} {"idéalB",7} {"arrivés",7}");
			foreach (IGrouping<string, Result> g in _results.GroupBy(r => r.Sc.Id))
			{
				Scenario sc = g.First().Sc;
				List<Result> ok = g.Where(r => r.Arrived).ToList();
				string bot = ok.Count > 0 ? F(ok.Average(r => r.Time)) : "  -  ";
				string delta = ok.Count > 0 ? S(ok.Average(r => r.Time) - sc.RefTime) : "  -  ";
				sb.AppendLine($"[GOTO] {sc.Id,-18} {sc.Category,-7} {F(sc.RefTime),6} {bot,6} {delta,7} {F(sc.IdealBoost),7} {ok.Count + "/" + g.Count(),7}");
			}
			foreach (IGrouping<string, Result> g in _results.Where(r => r.Arrived).GroupBy(r => r.Sc.Category))
			{
				float meanDelta = (float)g.Average(r => r.Time - r.Sc.RefTime);
				int faster = g.Count(r => r.Time < r.Sc.RefTime);
				sb.AppendLine($"[GOTO] catégorie {g.Key} : écart moyen {S(meanDelta)} s, plus rapide que Titan {faster}/{g.Count()}");
			}
			int timeouts = _results.Count(r => !r.Arrived);
			if (timeouts > 0) sb.AppendLine($"[GOTO] {timeouts} timeout(s)");
			sb.AppendLine($"[GOTO] CSV : {_resultsPath}");
			Console.Write(sb.ToString());
		}

		internal static string F(double v) => v.ToString("0.000", CultureInfo.InvariantCulture);
		internal static string S(double v) => (v >= 0 ? "+" : "") + F(v);

		private sealed class Result
		{
			public Scenario Sc;
			public int Run;
			public bool Arrived;
			public float Time, Lateral, MaxLateral, Speed, ApplyLatency;
			public int BoostUsed, Jumps, Dashes;
			public string Mode;

			public const string CsvHeader =
				"id,category,run,distance,v0,angle_deg,titan_time,bot_time,delta,delta_pct,arrived,"
				+ "lateral,max_lateral,bot_speed,titan_speed,bot_boost_used,titan_boost_used,bot_jumps,titan_dashes,"
				+ "ideal_no_boost,ideal_boost,apply_latency,mode,bot_dashes";

			public string CsvLine()
			{
				string I(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
				return string.Join(",", Sc.Id, Sc.Category, Run, I(Sc.Distance), I(Sc.V0), I(Sc.AngleToTarget),
					I(Sc.RefTime), I(Time), I(Time - Sc.RefTime), I((Time - Sc.RefTime) / Sc.RefTime * 100f),
					Arrived ? 1 : 0, I(Lateral), I(MaxLateral), I(Speed), I(Sc.RefSpeedAtTarget), BoostUsed,
					I(Sc.RefBoostUsed), Jumps, Sc.RefDashes, I(Sc.IdealNoBoost), I(Sc.IdealBoost), I(ApplyLatency), Mode, Dashes);
			}

			public string ConsoleLine()
			{
				string status = Arrived ? "" : "  TIMEOUT";
				float pct = (Time - Sc.RefTime) / Sc.RefTime * 100f;
				return $"[GOTO] {Sc.Id} {Sc.Category} run{Run} dist={Sc.Distance:0} v0={Sc.V0:0} angle={Sc.AngleToTarget:0}° | "
					+ $"titan={F(Sc.RefTime)}s bot={F(Time)}s écart={S(Time - Sc.RefTime)}s ({pct:+0;-0}%){status} | "
					+ $"lat={Lateral:+0;-0} latMax={MaxLateral:0} vArr={Speed:0} (titan {Sc.RefSpeedAtTarget:0}) "
					+ $"boost={BoostUsed} (titan {Sc.RefBoostUsed:0}) sauts={Jumps} dashes={Dashes} (titan {Sc.RefDashes}) | "
					+ $"idéal noB={F(Sc.IdealNoBoost)} B={F(Sc.IdealBoost)}";
			}

			public string ManualLine()
			{
				string status = Arrived ? "" : "  TIMEOUT";
				return $"[GOTO] {Sc.Id} (course {Run}) dist={Sc.Distance:0} v0={Sc.V0:0} angle={Sc.AngleToTarget:+0;-0}° | "
					+ $"temps={F(Time)}s{status} | lat={Lateral:+0;-0} latMax={MaxLateral:0} vArr={Speed:0} "
					+ $"boost={BoostUsed} sauts={Jumps} dashes={Dashes}";
			}
		}
	}
}
