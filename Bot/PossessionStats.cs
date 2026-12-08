using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using RedUtils;
using RedUtils.Math;

namespace Bot
{
	/// <summary>
	/// Mesure, en match, des <b>pertes de possession sans toucher</b> : notre équipe est
	/// <c>Possessed</c> ou <c>Contested</c>, et la touche suivante est adverse, sans qu'aucun de nos bots
	/// n'ait touché la balle entre-temps. Sert à trouver les situations où nous sommes trop lents.
	///
	/// <para><b>Inerte par défaut.</b> Ne s'active que si <c>REDBOT_POSSESSION_STATS</c> donne un dossier
	/// (<c>tests/possession/possession-stats.ps1</c>), jamais en jeu. Une seule voiture par équipe écrit
	/// (la plus petite d'index) ; chaque bot publie son intent et son action sur un tableau partagé
	/// (statique : les coéquipiers d'une même version partagent le processus, en jeu comme au banc).</para>
	///
	/// <para><b>Épisode</b> : il s'ouvre au premier tick, depuis la dernière touche, où l'état stabilisé
	/// est <c>Possessed</c> ou <c>Contested</c> ; il se ferme à la touche suivante (<c>outcome</c> = nous /
	/// eux) ou à un engagement (reset, non écrit). Tous les épisodes nous/eux sont écrits, pour calculer
	/// des taux de perte ; les pertes portent en plus des instantanés complets (balle + voitures),
	/// ramenés au point de vue de l'équipe bleue, réutilisables en state setting.</para>
	/// </summary>
	internal sealed class PossessionStats
	{
		/// <summary>Intent et action de chaque voiture de l'équipe, publiés à chaque tick.</summary>
		private static readonly ConcurrentDictionary<int, (string intent, string action, string role)> Board = new();

		private const float SnapshotPeriod = 0.05f;
		private const float SnapshotKeep = 3f;
		/// <summary>Instantané « juste avant » une perte : celui d'il y a autant de secondes.</summary>
		private const float PreTouchLead = 1f;

		private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

		private readonly string _path;
		private readonly int _team;

		private float _lastTouchTime = -1f;
		private string _lastTouchTeam = "aucune";
		private float _kickoffEnd = -1f;
		private bool _wasKickoffPause = true;
		private Episode _ep;
		private readonly Queue<(float time, object snap)> _ring = new();
		private float _lastSnapTime = -1f;

		private PossessionStats(string path, int team) { _path = path; _team = team; }

		public static readonly bool Enabled = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("REDBOT_POSSESSION_STATS"));

		public static PossessionStats Create(string carName, int team, int index)
		{
			string dir = Environment.GetEnvironmentVariable("REDBOT_POSSESSION_STATS");
			if (string.IsNullOrWhiteSpace(dir))
				return null;
			Directory.CreateDirectory(dir);
			string safe = carName.Replace(' ', '_').Replace('(', '_').Replace(')', '_');
			return new PossessionStats(Path.Combine(dir, $"{safe}_t{team}_i{index}_{Guid.NewGuid():N}.jsonl"), team);
		}

		/// <summary>À appeler par chaque bot, à chaque tick, quand la mesure est active.</summary>
		public static void Post(int index, string intent, IAction action, string role)
			=> Board[index] = (intent ?? "none", action?.GetType().Name ?? "none", role ?? "-");

		private sealed class Episode
		{
			public float T0, SinceKickoff, SincePrevTouch;
			public string State0, Raw0, PrevTouch;
			public float OurEta0, TheirEta0, OppDist0;
			public int Attacker;
			public object Ball0, Cars0, Snap0;
			public readonly Dictionary<int, float> MinDist = new();
			public readonly List<string> AttackerIntents = new(), AttackerActions = new();
			public float TimePossessed, TimeContested, TimeNotPossessed;
			public bool AttackerLeftGround;
		}

		/// <summary>Un tick, vu par la voiture qui écrit pour l'équipe.</summary>
		public void Update(RUBot bot, GameStateMode state, GameStateMode raw, float ourEta, float theirEta, float oppDist)
		{
			float now = Game.Time;
			BallTouch touch = Ball.LatestTouch;

			// Pause d'engagement (compte à rebours compris) : rien ne compte, l'épisode en cours est abandonné.
			if (Game.IsKickoffPause)
			{
				_ep = null;
				_ring.Clear();
				_wasKickoffPause = true;
				if (touch != null) _lastTouchTime = touch.Time;
				_lastTouchTeam = "aucune";
				return;
			}
			if (_wasKickoffPause)
			{
				_wasKickoffPause = false;
				_kickoffEnd = now;
			}

			if (touch != null && touch.Time != _lastTouchTime)
			{
				_lastTouchTime = touch.Time;
				string team = touch.Team == _team ? "nous" : "eux";
				if (_ep != null)
					Close(bot, team, touch, now);
				_lastTouchTeam = team;
			}

			// État stabilisé (celui qui pilote le bot) ET état brut : l'état stabilisé garde « Contested »
			// ~0,25 s après un reset alors que le brut dit déjà NotPossessed.
			if (_ep == null && IsOurs(state) && IsOurs(raw))
				Open(bot, state, raw, ourEta, theirEta, oppDist, now);

			if (_ep != null)
				Track(bot, state, now);
		}

		private static bool IsOurs(GameStateMode s) => s == GameStateMode.Possessed || s == GameStateMode.Contested;

		private void Open(RUBot bot, GameStateMode state, GameStateMode raw, float ourEta, float theirEta, float oppDist, float now)
		{
			List<Car> ours = OurCars(bot);
			var ep = new Episode
			{
				T0 = now, SinceKickoff = now - _kickoffEnd, SincePrevTouch = _lastTouchTime < 0 ? -1f : now - _lastTouchTime,
				State0 = state.ToString(), Raw0 = raw.ToString(), PrevTouch = _lastTouchTeam,
				OurEta0 = Clean(ourEta), TheirEta0 = Clean(theirEta), OppDist0 = Clean(oppDist),
			};

			// Attaquant : celui qui se déclare Attacker, sinon le plus rapide sur la balle.
			Car attacker = null;
			foreach (Car c in ours)
				if (Board.TryGetValue(c.Index, out var b) && b.role == "Attacker") attacker = c;
			attacker ??= ours.OrderBy(EtaFor).FirstOrDefault() ?? bot.Me;
			ep.Attacker = attacker.Index;

			ep.Ball0 = BallInfo();
			ep.Cars0 = CarsInfo(bot, withEta: true);
			ep.Snap0 = Snapshot(bot);
			_ep = ep;
			_ring.Clear();
			_lastSnapTime = -1f;
		}

		private void Track(RUBot bot, GameStateMode state, float now)
		{
			float dt = bot.DeltaTime;
			if (state == GameStateMode.Possessed) _ep.TimePossessed += dt;
			else if (state == GameStateMode.Contested) _ep.TimeContested += dt;
			else _ep.TimeNotPossessed += dt;

			foreach (Car c in OurCars(bot))
			{
				float d = c.Location.Dist(Ball.Location);
				_ep.MinDist[c.Index] = _ep.MinDist.TryGetValue(c.Index, out float m) ? MathF.Min(m, d) : d;
				if (c.Index == _ep.Attacker)
				{
					if (!c.IsGrounded) _ep.AttackerLeftGround = true;
					if (Board.TryGetValue(c.Index, out var b))
					{
						if (!_ep.AttackerIntents.Contains(b.intent)) _ep.AttackerIntents.Add(b.intent);
						if (!_ep.AttackerActions.Contains(b.action)) _ep.AttackerActions.Add(b.action);
					}
				}
			}

			if (_lastSnapTime < 0 || now - _lastSnapTime >= SnapshotPeriod)
			{
				_lastSnapTime = now;
				_ring.Enqueue((now, Snapshot(bot)));
				while (_ring.Count > 0 && now - _ring.Peek().time > SnapshotKeep) _ring.Dequeue();
			}
		}

		private void Close(RUBot bot, string outcome, BallTouch touch, float now)
		{
			Episode ep = _ep;
			_ep = null;
			bool loss = outcome == "eux";

			Car toucher = touch.PlayerIndex >= 0 && touch.PlayerIndex < Cars.AllCars.Count ? Cars.AllCars[touch.PlayerIndex] : null;
			Car att = Cars.AllCars.FirstOrDefault(c => c.Index == ep.Attacker);
			float mirror = _team == 1 ? -1f : 1f;

			object pre = null;
			if (loss)
			{
				// Instantané d'environ PreTouchLead avant la touche adverse (jamais avant l'ouverture).
				float want = MathF.Max(now - PreTouchLead, ep.T0);
				float best = float.MaxValue;
				foreach (var (t, s) in _ring)
				{
					float d = MathF.Abs(t - want);
					if (d < best) { best = d; pre = s; }
				}
				pre ??= ep.Snap0;
			}

			var record = new Dictionary<string, object>
			{
				["outcome"] = outcome,
				["t0"] = R(ep.T0, 2),
				["duration"] = R(now - ep.T0, 3),
				["sinceKickoff"] = R(ep.SinceKickoff, 2),
				["state0"] = ep.State0,
				["raw0"] = ep.Raw0,
				["prevTouch"] = ep.PrevTouch,
				["sincePrevTouch"] = R(ep.SincePrevTouch, 3),
				["ourEta0"] = R(ep.OurEta0, 3),
				["theirEta0"] = R(ep.TheirEta0, 3),
				["oppDist0"] = R(ep.OppDist0, 0),
				["attacker"] = ep.Attacker,
				["ball0"] = ep.Ball0,
				["cars0"] = ep.Cars0,
				["timePossessed"] = R(ep.TimePossessed, 2),
				["timeContested"] = R(ep.TimeContested, 2),
				["timeNotPossessed"] = R(ep.TimeNotPossessed, 2),
				["attackerIntents"] = ep.AttackerIntents,
				["attackerActions"] = ep.AttackerActions,
				["attackerLeftGround"] = ep.AttackerLeftGround,
				["minDist"] = ep.MinDist.ToDictionary(kv => kv.Key.ToString(), kv => R(kv.Value, 0)),
				["touch"] = new Dictionary<string, object>
				{
					["index"] = touch.PlayerIndex,
					["loc"] = V(new Vec3(touch.Location.x * mirror, touch.Location.y * mirror, touch.Location.z), 0),
					["tGrounded"] = toucher?.IsGrounded,
					["tSpeed"] = toucher == null ? null : R(toucher.Velocity.Length(), 0),
					["attackerDist"] = att == null ? null : R(att.Location.Dist(touch.Location), 0),
				},
			};
			if (loss)
			{
				record["snap0"] = ep.Snap0;
				record["snapPre"] = pre;
				record["snapTouch"] = Snapshot(bot);
			}

			// Écrit tout de suite : le banc ne prévient pas le bot de la fin du match.
			File.AppendAllText(_path, JsonSerializer.Serialize(record, Json) + "\n");
		}

		// ------------------------------------------------------------------ helpers

		private List<Car> OurCars(RUBot bot) => Cars.AllCars.Where(c => c.Team == _team).ToList();

		private static float EtaFor(Car car)
		{
			BallSlice slice = Ball.Prediction.Find(s => Movement.EtaFor(car, s.Location) <= s.Time - Game.Time);
			return slice == null ? float.MaxValue : slice.Time - Game.Time;
		}

		private static float Clean(float v) => float.IsFinite(v) && v < 1e6f ? v : -1f;

		private static double R(float v, int digits) => float.IsFinite(v) ? Math.Round(v, digits) : -1;

		private float[] V(Vec3 v, int digits)
			=> new[] { (float)Math.Round(v.x, digits), (float)Math.Round(v.y, digits), (float)Math.Round(v.z, digits) };

		/// <summary>Vecteur ramené au point de vue bleu (rotation de 180° autour de z si on est orange).</summary>
		private Vec3 M(Vec3 v) => _team == 1 ? new Vec3(-v.x, -v.y, v.z) : v;

		private object BallInfo()
		{
			Vec3 loc = M(Ball.Location), vel = M(Ball.Velocity);
			return new Dictionary<string, object>
			{
				["loc"] = V(loc, 0), ["vel"] = V(vel, 0),
				["z"] = R(Ball.Location.z, 0), ["speed"] = R(Ball.Velocity.Length(), 0),
			};
		}

		private object CarsInfo(RUBot bot, bool withEta)
		{
			var list = new List<object>();
			foreach (Car c in Cars.AllCars)
			{
				Vec3 toBall = Ball.Location - c.Location;
				float angle = c.Forward.FlatNorm().FlatAngle(toBall.FlatNorm()) * 180f / MathF.PI;
				Board.TryGetValue(c.Index, out var b);
				bool us = c.Team == _team;
				list.Add(new Dictionary<string, object>
				{
					["index"] = c.Index,
					["us"] = us,
					["dist"] = R(c.Location.Dist(Ball.Location), 0),
					["speed"] = R(c.Velocity.Length(), 0),
					["speedToBall"] = R(c.Velocity.Dot(toBall.Normalize()), 0),
					["angleToBall"] = R(angle, 0),
					["boost"] = c.Boost,
					["grounded"] = c.IsGrounded,
					["demolished"] = c.IsDemolished,
					["eta"] = withEta && !c.IsDemolished ? R(Clean(EtaFor(c)), 3) : null,
					["intent"] = us ? b.intent : null,
					["action"] = us ? b.action : null,
					["role"] = us ? b.role : null,
				});
			}
			return list;
		}

		/// <summary>État complet (balle + voitures), au point de vue bleu : de quoi rejouer en state setting.</summary>
		private object Snapshot(RUBot bot)
		{
			var cars = new List<object>();
			foreach (Car c in Cars.AllCars)
			{
				// Rotation RLBot (pitch, yaw, roll) ; vue bleue = yaw + pi.
				float yaw = c.Rotation.y;
				if (_team == 1) yaw = yaw > 0 ? yaw - MathF.PI : yaw + MathF.PI;
				cars.Add(new Dictionary<string, object>
				{
					["index"] = c.Index,
					["us"] = c.Team == _team,
					["loc"] = V(M(c.Location), 1),
					["vel"] = V(M(c.Velocity), 1),
					["angVel"] = V(M(c.AngularVelocity), 3),
					["rot"] = new[] { (float)Math.Round(c.Rotation.x, 4), (float)Math.Round(yaw, 4), (float)Math.Round(c.Rotation.z, 4) },
					["boost"] = c.Boost,
					["grounded"] = c.IsGrounded,
					["demolished"] = c.IsDemolished,
				});
			}
			return new Dictionary<string, object>
			{
				["time"] = R(Game.Time, 3),
				["ball"] = new Dictionary<string, object>
				{
					["loc"] = V(M(Ball.Location), 1), ["vel"] = V(M(Ball.Velocity), 1), ["angVel"] = V(M(Ball.AngularVelocity), 3),
				},
				["cars"] = cars,
			};
		}
	}
}
