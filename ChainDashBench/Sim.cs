using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RedUtils;
using RedUtils.Interop;
using RedUtils.Math;
using RLBotDotNet;
using N = RedUtils.Interop.RocketSimNative;

namespace ChainDash
{
	/// <summary>Résultat d'un scénario simulé.</summary>
	internal sealed class RunResult
	{
		public Scenario Sc;
		public bool Arrived;
		/// <summary>Temps d'arrivée (s), ou durée du timeout.</summary>
		public float Time;
		public float Lateral, MaxLateral, Speed, BoostUsed, MaxZ;
		public int Dashes, ChainedDashes, Entries;
		/// <summary>Premier instant (s) où la vitesse au sol atteint <see cref="Sim.Supersonic"/>, avant
		/// l'arrivée ; NaN si jamais.</summary>
		public float TimeToSupersonic = float.NaN;

		/// <summary>Référence du score : l'idéal en ligne droite avec boost (même échelle pour tous
		/// les cas, y compris les synthétiques qui n'ont pas de temps de Titan).</summary>
		public float Ref => Sc.IdealBoost > 0f ? Sc.IdealBoost : Sc.RefTime;

		/// <summary>
		/// Score du cas, plus petit = mieux : temps / idéal avec boost (&lt; 1 = bat le boost en ligne
		/// droite). Timeout : temps × 1,5. Pénalité si la cible est manquée de plus de
		/// <see cref="Sim.LateralTolerance"/> au franchissement (+0,1 par 100 uu au-delà).
		/// </summary>
		public float Score
		{
			get
			{
				float t = Arrived ? Time : Time * 1.5f;
				float lat = MathF.Max(0f, MathF.Abs(Lateral) - Sim.LateralTolerance) / 1000f;
				return t / Ref + lat;
			}
		}
	}

	/// <summary>
	/// Simulation d'un scénario dans RocketGPU (façade CPU RocketGPUC), avec le contrôleur du bot.
	///
	/// <para><b>Une arène neuve par simulation</b> : les pads de boost ramassés et le compteur de
	/// ticks ne fuient pas d'un essai à l'autre, donc un même réglage donne toujours le même
	/// résultat, quel que soit l'ordre ou le nombre de threads.</para>
	///
	/// <para><b>Ce que voit le contrôleur</b> : uniquement ce que le paquet RLBot donne en jeu
	/// (<see cref="Fill"/>). <c>IsGrounded</c> = <c>isOnGround</c> de RocketGPU, l'équivalent du
	/// <c>has_wheel_contact</c> de RLBot. Les entrées calculées sur l'état du tick N s'appliquent au
	/// tick N+1, comme en jeu.</para>
	/// </summary>
	internal static class Sim
	{
		public const float TickRate = 120f;
		public const float LateralTolerance = 100f;
		/// <summary>Seuil du supersonique (uu/s), comme <c>Car.IsSupersonic</c> et extend_scenarios.py.</summary>
		public const float Supersonic = 2200f;
		/// <summary>Le contrôleur ne tourne qu'un tick sur N (entrées tenues entre-temps) : bot à 60 Hz si 2.</summary>
		public static int CtlEvery = 1;
		/// <summary>Latence supplémentaire (ticks) avant que les entrées s'appliquent, comme en jeu.</summary>
		public static int ExtraDelay = 0;
		/// <summary>Perturbation du départ, comme en jeu après le state setting (la voiture rebondit encore
		/// sur sa suspension) : décalage de hauteur (uu), vitesse verticale (uu/s), vitesse au sol (uu/s,
		/// le long de la vitesse ou du nez si à l'arrêt). Défaut : aucune.</summary>
		public static float StartDz = 0f, StartDvz = 0f, StartDv = 0f;
		/// <summary>Mode « comme en jeu » : un contact au sol (3 roues) plus court que ce nombre de ticks ne
		/// rend pas le dodge, et le contrôleur ne voit « au sol » qu'à partir de ce tick de contact. Mesuré
		/// le 5 déc. 2026 : en jeu chaque contact dure un tick de moins qu'au banc (2 ticks au banc → 1 en
		/// jeu, 1 → 0). 1 = physique brute du banc (défaut).</summary>
		public static int MinContact = 1;
		private const float BallRestZ = 93.15f;

		/// <summary>Poids des catégories dans le score global. Le jeu ouvert est ce qu'on cherche à
		/// battre ; les coups d'envoi de Titan mesurent sa routine d'engagement.</summary>
		public static float Weight(Scenario sc) => sc.Category == "jeu" ? 3f : 1f;

		public static bool Init(out string error)
		{
			error = null;
			try
			{
				if (N.IsInitialized() != 0) return true;
				string meshes = RocketSimArena.ResolveMeshDir();
				if (meshes == null)
				{
					error = "meshes de collision introuvables (soccar/*.cmf) : lancer native/build-native.ps1 puis rebuilder le banc.";
					return false;
				}
				if (N.Init(meshes) != 0)
				{
					error = $"rsc_init a échoué sur {meshes}.";
					return false;
				}
				return true;
			}
			catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
			{
				error = $"RocketGPUC.dll indisponible ({e.Message}) : lancer native/build-native.ps1 -SkipCuda puis rebuilder le banc.";
				return false;
			}
		}

		/// <summary>Simule un scénario. <paramref name="trace"/> : une ligne CSV par tick si non null.</summary>
		public static RunResult Run(Scenario sc, ChainDashParams p, List<string> trace = null)
		{
			IntPtr arena = N.ArenaCreate(TickRate);
			if (arena == IntPtr.Zero) throw new InvalidOperationException("rsc_arena_create a échoué.");
			try
			{
				uint id = N.ArenaAddCar(arena, 0);
				if (id == 0) throw new InvalidOperationException("rsc_arena_add_car a échoué.");

				Vec3 spot = ParkingSpot(sc);
				N.BallSetState(arena, new N.RSBallState { Pos = new N.RSVec3(spot.x, spot.y, BallRestZ) });
				N.CarSetState(arena, id, StartState(sc));

				var ctl = new ChainDashController(p);
				var car = new Car();
				Controller held = new Controller();
				int streak = 0, airFlipped = 0, airDoubleJumped = 0;
				var pending = new Queue<Controller>();
				var r = new RunResult { Sc = sc };
				int maxTicks = (int)MathF.Ceiling(MathF.Max(sc.RefTime * 3f, sc.RefTime + 2f) * TickRate);

				float prevP = sc.Progress(sc.StartLocation);
				Vec3 prevLoc = sc.StartLocation;
				float startBoost = sc.StartBoost;
				float boost = startBoost;

				for (int tick = 0; ; tick++)
				{
					N.CarGetState(arena, id, out N.RSCarState s);
					if (s.IsOnGround != 0)
					{
						streak++;
					}
					else
					{
						if (streak > 0 && streak < MinContact && airFlipped != 0)
						{
							// Contact trop bref : comme en jeu, le dodge n'est pas rendu.
							s.HasFlipped = airFlipped;
							s.HasDoubleJumped = airDoubleJumped;
							N.CarSetState(arena, id, s);
						}
						streak = 0;
						airFlipped = s.HasFlipped;
						airDoubleJumped = s.HasDoubleJumped;
					}
					Fill(car, s);
					if (s.IsOnGround != 0 && streak < MinContact) car.IsGrounded = false;
					boost = s.Boost;
					Vec3 loc = car.Location;
					float prog = sc.Progress(loc);
					r.MaxLateral = MathF.Max(r.MaxLateral, MathF.Abs(sc.Lateral(loc)));
					r.MaxZ = MathF.Max(r.MaxZ, loc.z);
					if (float.IsNaN(r.TimeToSupersonic) && car.Velocity.FlatLen() >= Supersonic)
						r.TimeToSupersonic = tick / TickRate;

					if (tick > 0 && prog >= sc.Length)
					{
						float a = prog > prevP ? Utils.Cap((sc.Length - prevP) / (prog - prevP), 0f, 1f) : 1f;
						r.Arrived = true;
						r.Time = (tick - 1 + a) / TickRate;
						r.Lateral = sc.Lateral(prevLoc + (loc - prevLoc) * a);
						r.Speed = car.Velocity.FlatLen();
						break;
					}
					if (tick >= maxTicks)
					{
						r.Arrived = false;
						r.Time = tick / TickRate;
						r.Lateral = sc.Lateral(loc);
						r.Speed = car.Velocity.FlatLen();
						break;
					}

					// Fréquence du contrôleur et latence d'application (défaut : 120 Hz, entrées au tick suivant).
					if (tick % CtlEvery == 0)
						held = ctl.Step(car, sc.Target, CtlEvery / TickRate);
					pending.Enqueue(held);
					Controller c = pending.Count > ExtraDelay ? pending.Dequeue() : new Controller();
					trace?.Add(TraceLine(tick, car, s, c, ctl, sc));

					var rc = new N.RSCarControls
					{
						Throttle = c.Throttle, Steer = c.Steer,
						Pitch = c.Pitch, Yaw = c.Yaw, Roll = c.Roll,
						Jump = c.Jump ? 1 : 0, Boost = c.Boost ? 1 : 0, Handbrake = c.Handbrake ? 1 : 0,
					};
					N.CarSetControls(arena, id, rc);
					N.ArenaStep(arena, 1);

					prevP = prog;
					prevLoc = loc;
				}

				r.BoostUsed = startBoost - boost;
				r.Dashes = ctl.Dashes;
				r.ChainedDashes = ctl.ChainedDashes;
				r.Entries = ctl.Entries;
				return r;
			}
			finally
			{
				N.ArenaDestroy(arena);
			}
		}

		/// <summary>
		/// Évalue chaque jeu de réglages sur tous les scénarios, en parallèle (un job par couple).
		/// Rend, par réglage, le score pondéré et les résultats par scénario.
		/// </summary>
		public static (float Score, RunResult[] Runs)[] Evaluate(IList<ChainDashParams> cands, IList<Scenario> scs, int threads)
		{
			var runs = new RunResult[cands.Count, scs.Count];
			Parallel.For(0, cands.Count * scs.Count, new ParallelOptions { MaxDegreeOfParallelism = threads }, job =>
			{
				int ci = job / scs.Count, si = job % scs.Count;
				runs[ci, si] = Run(scs[si], cands[ci]);
			});

			var outp = new (float, RunResult[])[cands.Count];
			for (int ci = 0; ci < cands.Count; ci++)
			{
				var row = new RunResult[scs.Count];
				float sum = 0f, wsum = 0f;
				for (int si = 0; si < scs.Count; si++)
				{
					row[si] = runs[ci, si];
					float w = Weight(scs[si]);
					sum += w * row[si].Score;
					wsum += w;
				}
				outp[ci] = (sum / wsum, row);
			}
			return outp;
		}

		/// <summary>État de départ : celui que GoToBot pose par state setting (saut et flip
		/// disponibles), plus l'orientation complète.</summary>
		private static Vec3 PerturbedVelocity(Scenario sc, Mat3x3 m)
		{
			Vec3 v = sc.StartVelocity;
			Vec3 flat = v.Flatten();
			Vec3 dir = flat.Length() > 50f ? flat.Normalize() : m.Forward.FlatNorm();
			float sp = MathF.Max(0f, flat.Length() + StartDv);
			Vec3 nv = flat.Length() > 50f ? dir * sp : flat + dir * StartDv;
			if (nv.Dot(dir) < 0f) nv = Vec3.Zero;
			return new Vec3(nv.x, nv.y, v.z + StartDvz);
		}

		private static N.RSCarState StartState(Scenario sc)
		{
			Mat3x3 m = new Mat3x3(sc.StartRotation);
			bool grounded = sc.StartLocation.z < 30f && m.Up.z > 0.9f;
			return new N.RSCarState
			{
				Pos = RocketSimArena.ToRS(sc.StartLocation + new Vec3(0f, 0f, StartDz)),
				Vel = RocketSimArena.ToRS(PerturbedVelocity(sc, m)),
				AngVel = RocketSimArena.ToRS(sc.StartAngularVelocity),
				Forward = RocketSimArena.ToRS(m.Forward),
				Right = RocketSimArena.ToRS(m.Right),
				Up = RocketSimArena.ToRS(m.Up),
				IsOnGround = grounded ? 1 : 0,
				Boost = sc.StartBoost,
				TimeSinceBoosted = 1f,
			};
		}

		/// <summary>Ce que le paquet RLBot donnerait de cette voiture. Rien de plus.</summary>
		private static void Fill(Car car, in N.RSCarState s)
		{
			car.Location = RocketSimArena.ToRU(s.Pos);
			car.Velocity = RocketSimArena.ToRU(s.Vel);
			car.AngularVelocity = RocketSimArena.ToRU(s.AngVel);
			car.Orientation = new Mat3x3(RocketSimArena.ToRU(s.Forward), RocketSimArena.ToRU(s.Right), RocketSimArena.ToRU(s.Up));
			car.LocalAngularVelocity = car.Local(car.AngularVelocity);
			car.IsGrounded = s.IsOnGround != 0;
			car.HasJumped = s.HasJumped != 0;
			car.HasDoubleJumped = s.HasDoubleJumped != 0;
			car.Boost = (int)MathF.Round(s.Boost);
			car.IsDemolished = s.IsDemoed != 0;
			car.IsSupersonic = car.Velocity.Length() >= Supersonic;
		}

		private static Vec3 ParkingSpot(Scenario sc)
		{
			var spots = new[]
			{
				new Vec3(-3000, -4000, 0), new Vec3(3000, -4000, 0), new Vec3(-3000, 4000, 0), new Vec3(3000, 4000, 0),
				new Vec3(-3500, 0, 0), new Vec3(3500, 0, 0), new Vec3(0, -4300, 0), new Vec3(0, 4300, 0),
			};
			return spots.OrderByDescending(p => DistToSegment(p, sc.StartLocation, sc.Target)).First();
		}

		private static float DistToSegment(Vec3 p, Vec3 a, Vec3 b)
		{
			Vec3 ab = (b - a).Flatten();
			float t = Utils.Cap((p - a).Flatten().Dot(ab) / MathF.Max(ab.Dot(ab), 1f), 0f, 1f);
			return (a.Flatten() + ab * t - p.Flatten()).Length();
		}

		// ---------------------------------------------------------------- trace

		public const string TraceHeader =
			"tick,t,phase,x,y,z,speed,vz,pitch_deg,roll_deg,grounded,has_jumped,has_flipped,is_flipping,"
			+ "progress,lateral,in_throttle,in_steer,in_pitch,in_yaw,in_roll,in_jump,in_boost,dashes,chained,in_hb,"
			+ "vx,vy,wx,wy,wz,fx,fy,fz,rx,ry,rz,ux,uy,uz";

		private static string TraceLine(int tick, Car car, in N.RSCarState s, Controller c, ChainDashController ctl, Scenario sc)
		{
			static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
			float pitch = MathF.Asin(Utils.Cap(car.Forward.z, -1f, 1f)) * 180f / MathF.PI;
			float roll = MathF.Atan2(-car.Right.z, car.Up.z) * 180f / MathF.PI;
			return string.Join(",",
				tick, F(tick / TickRate), ctl.State, F(car.Location.x), F(car.Location.y), F(car.Location.z),
				F(car.Velocity.FlatLen()), F(car.Velocity.z), F(pitch), F(roll),
				s.IsOnGround, s.HasJumped, s.HasFlipped, s.IsFlipping,
				F(sc.Progress(car.Location)), F(sc.Lateral(car.Location)),
				F(c.Throttle), F(c.Steer), F(c.Pitch), F(c.Yaw), F(c.Roll), c.Jump ? 1 : 0, c.Boost ? 1 : 0,
				ctl.Dashes, ctl.ChainedDashes, c.Handbrake ? 1 : 0,
				F(s.Vel.X), F(s.Vel.Y), F(s.AngVel.X), F(s.AngVel.Y), F(s.AngVel.Z),
				F(s.Forward.X), F(s.Forward.Y), F(s.Forward.Z), F(s.Right.X), F(s.Right.Y), F(s.Right.Z),
				F(s.Up.X), F(s.Up.Y), F(s.Up.Z));
		}
	}
}
