using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RedUtils;
using RedUtils.Interop;
using RedUtils.Math;
using RLBotDotNet;
using N = RedUtils.Interop.RocketSimNative;

namespace ParkBench
{
	/// <summary>
	/// Banc « se garer » : pour chaque scénario (cible, direction voulue, départ), fait tourner
	/// <see cref="ParkController"/> dans une arène RocketGPU neuve et mesure si la voiture finit
	/// <b>garée</b> : à moins de la tolérance de position, de cap, et arrêtée, de façon continue pendant
	/// <see cref="HoldTime"/>. La mesure est celle du banc, pas l'<c>IsParked</c> du contrôleur.
	///
	/// <code>
	/// ParkBench [--out DIR] [--threads N] [--timeout S] [--only TEXTE] [--trace ID]
	/// </code>
	/// </summary>
	public static class Program
	{
		private const float TickRate = 120f;
		private const float HoldTime = 0.25f;
		private const float ReachRadius = 250f;
		private const float CarRestZ = 17f;

		private sealed class Scenario
		{
			public string Id, TargetName;
			public Vec3 Target, Dir, Start;
			public float StartYaw, StartSpeed, Bearing, StartDist;
			public string Heading;
		}

		private sealed class Result
		{
			public Scenario Sc;
			public bool Parked;
			public float Time;            // instant où la voiture est garée (début du maintien), ou timeout
			public float FinalDist, FinalYaw, FinalSpeed;
			public float Overshoot;       // distance max à la cible après l'avoir approchée à < ReachRadius
			public float BoostUsed;
		}

		public static int Main(string[] args)
		{
			string outDir = null, only = null, trace = null;
			int threads = Math.Max(1, Environment.ProcessorCount - 1);
			float timeout = 8f;
			for (int i = 0; i < args.Length; i++)
			{
				switch (args[i])
				{
					case "--out": outDir = args[++i]; break;
					case "--threads": threads = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
					case "--timeout": timeout = float.Parse(args[++i], CultureInfo.InvariantCulture); break;
					case "--only": only = args[++i]; break;
					case "--trace": trace = args[++i]; break;
					default: Console.WriteLine($"option inconnue : {args[i]}"); return 2;
				}
			}

			if (!Init(out string err)) { Console.WriteLine("ÉCHEC : " + err); return 1; }

			List<Scenario> scs = Scenarios();
			if (only != null) scs = scs.Where(s => s.Id.Contains(only)).ToList();
			var p = new ParkParams();

			if (trace != null)
			{
				Scenario sc = scs.FirstOrDefault(s => s.Id == trace) ?? throw new ArgumentException($"scénario {trace} inconnu");
				var lines = new List<string> { "t,phase,x,y,speed,vfwd,dist,yaw_err,aim_x,aim_y,throttle,steer,hb,boost,grounded" };
				Result r1 = Run(sc, p, timeout, lines);
				Directory.CreateDirectory(outDir ?? ".");
				string path = Path.Combine(outDir ?? ".", $"trace_{trace}.csv");
				File.WriteAllLines(path, lines);
				Console.WriteLine($"{Describe(r1)}\ntrace : {Path.GetFullPath(path)}");
				return 0;
			}

			var results = new Result[scs.Count];
			Parallel.For(0, scs.Count, new ParallelOptions { MaxDegreeOfParallelism = threads }, i => results[i] = Run(scs[i], p, timeout, null));

			string report = Report(results, p, timeout);
			Console.WriteLine(report);
			if (outDir != null)
			{
				Directory.CreateDirectory(outDir);
				File.WriteAllText(Path.Combine(outDir, "summary.txt"), report);
				File.WriteAllLines(Path.Combine(outDir, "results.csv"), new[] { "id,target,bearing,dist,heading,speed,parked,time,final_dist,final_yaw,final_speed,overshoot,boost" }
					.Concat(results.Select(r => string.Join(",", r.Sc.Id, r.Sc.TargetName, F(r.Sc.Bearing), F(r.Sc.StartDist), r.Sc.Heading, F(r.Sc.StartSpeed),
						r.Parked ? 1 : 0, F(r.Time), F(r.FinalDist), F(r.FinalYaw), F(r.FinalSpeed), F(r.Overshoot), F(r.BoostUsed)))));
				Console.WriteLine($"résultats : {Path.GetFullPath(outDir)}");
			}
			return 0;
		}

		// ------------------------------------------------------------------ scénarios

		/// <summary>
		/// Cibles typiques d'un placement (milieu, couverture devant notre but, poteau, côté, soutien),
		/// chacune abordée depuis 6 relèvements, 3 distances, 3 caps de départ et 3 vitesses. Les départs
		/// hors du terrain sont écartés.
		/// </summary>
		private static List<Scenario> Scenarios()
		{
			var targets = new (string Name, Vec3 Pos, Vec3 Dir)[]
			{
				("milieu", new Vec3(0, -1000, 0), new Vec3(0, 1, 0)),
				("couverture", new Vec3(0, -4500, 0), new Vec3(0, 1, 0)),
				("poteau", new Vec3(-700, -4550, 0), new Vec3(0.5f, 0.866f, 0)),
				("cote", new Vec3(2800, -2000, 0), new Vec3(-1, 0, 0)),
				("soutien", new Vec3(-1500, 1000, 0), new Vec3(0.6f, -0.8f, 0)),
			};
			float[] bearings = { 0, 60, 120, 180, 240, 300 };   // 0 = derrière la cible, sur la ligne d'arrivée
			float[] dists = { 700, 1500, 2600 };
			string[] headings = { "vers", "dir", "contre" };     // vers la cible / dans la direction voulue / à contresens
			float[] speeds = { 0, 1200, 2300 };

			var list = new List<Scenario>();
			foreach (var t in targets)
			{
				Vec3 d = t.Dir.FlatNorm();
				float baseAng = MathF.Atan2(-d.y, -d.x);   // direction cible → derrière
				foreach (float b in bearings)
				foreach (float dist in dists)
				{
					float a = baseAng + b * MathF.PI / 180f;
					Vec3 start = t.Pos + new Vec3(MathF.Cos(a), MathF.Sin(a), 0) * dist;
					if (MathF.Abs(start.x) > 3700 || MathF.Abs(start.y) > 4700 || MathF.Abs(start.x) + MathF.Abs(start.y) > 7400)
						continue;
					foreach (string h in headings)
					foreach (float v in speeds)
					{
						Vec3 face = h == "vers" ? (t.Pos - start).FlatNorm() : h == "dir" ? d : -d;
						list.Add(new Scenario
						{
							Id = $"{t.Name}-b{b:0}-d{dist:0}-{h}-v{v:0}",
							TargetName = t.Name, Target = t.Pos, Dir = d, Start = start,
							StartYaw = MathF.Atan2(face.y, face.x), StartSpeed = v, Bearing = b, StartDist = dist, Heading = h,
						});
					}
				}
			}
			return list;
		}

		// ------------------------------------------------------------------ simulation

		private static bool Init(out string error)
		{
			error = null;
			try
			{
				if (N.IsInitialized() != 0) return true;
				string meshes = RocketSimArena.ResolveMeshDir();
				if (meshes == null) { error = "meshes de collision introuvables (soccar/*.cmf) : native/build-native.ps1."; return false; }
				if (N.Init(meshes) != 0) { error = $"rsc_init a échoué sur {meshes}."; return false; }
				return true;
			}
			catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
			{
				error = $"RocketGPUC.dll indisponible ({e.Message}).";
				return false;
			}
		}

		private static Result Run(Scenario sc, ParkParams p, float timeout, List<string> trace)
		{
			IntPtr arena = N.ArenaCreate(TickRate);
			if (arena == IntPtr.Zero) throw new InvalidOperationException("rsc_arena_create a échoué.");
			try
			{
				uint id = N.ArenaAddCar(arena, 0);
				// Balle garée dans le coin le plus éloigné de la cible : elle ne doit pas gêner.
				var corners = new[] { new Vec3(-3500, -4600, 93.15f), new Vec3(3500, -4600, 93.15f), new Vec3(-3500, 4600, 93.15f), new Vec3(3500, 4600, 93.15f) };
				Vec3 ball = corners.OrderByDescending(c => MathF.Min(c.FlatDist(sc.Target), c.FlatDist(sc.Start))).First();
				N.BallSetState(arena, new N.RSBallState { Pos = new N.RSVec3(ball.x, ball.y, ball.z) });

				var m = new Mat3x3(new Vec3(0f, sc.StartYaw, 0f));
				N.CarSetState(arena, id, new N.RSCarState
				{
					Pos = RocketSimArena.ToRS(new Vec3(sc.Start.x, sc.Start.y, CarRestZ)),
					Vel = RocketSimArena.ToRS(m.Forward.FlatNorm() * sc.StartSpeed),
					Forward = RocketSimArena.ToRS(m.Forward), Right = RocketSimArena.ToRS(m.Right), Up = RocketSimArena.ToRS(m.Up),
					IsOnGround = 1, Boost = 100f, TimeSinceBoosted = 1f,
				});

				var ctl = new ParkController(p.Clone());
				var car = new Car();
				var r = new Result { Sc = sc, Time = timeout };
				int maxTicks = (int)(timeout * TickRate);
				int holdTicks = (int)MathF.Ceiling(HoldTime * TickRate);
				int held = 0;
				bool reached = false;
				float boost0 = 100f;

				for (int tick = 0; tick <= maxTicks; tick++)
				{
					N.CarGetState(arena, id, out N.RSCarState s);
					Fill(car, s);
					float dist = car.Location.FlatDist(sc.Target);
					Vec3 dl = car.Local(sc.Dir);
					float yaw = MathF.Abs(MathF.Atan2(dl.y, dl.x)) * 180f / MathF.PI;
					float speed = car.Velocity.FlatLen();
					r.FinalDist = dist; r.FinalYaw = yaw; r.FinalSpeed = speed; r.BoostUsed = boost0 - s.Boost;

					if (dist < ReachRadius) reached = true;
					if (reached) r.Overshoot = MathF.Max(r.Overshoot, dist);

					bool ok = dist < p.PosTolerance && yaw < p.YawToleranceDeg && speed < p.StopSpeed && car.IsGrounded;
					held = ok ? held + 1 : 0;
					if (held >= holdTicks)
					{
						r.Parked = true;
						r.Time = (tick - held + 1) / TickRate;
						break;
					}
					if (tick == maxTicks) break;

					Controller c = ctl.Step(car, sc.Target, sc.Dir, 1f / TickRate);
					trace?.Add(string.Join(",", F(tick / TickRate), ctl.State, F(car.Location.x), F(car.Location.y), F(speed),
						F(car.Velocity.Dot(car.Forward)), F(dist), F(ctl.YawErrorDeg), F(ctl.Aim.x), F(ctl.Aim.y),
						F(c.Throttle), F(c.Steer), c.Handbrake ? 1 : 0, c.Boost ? 1 : 0, car.IsGrounded ? 1 : 0));
					N.CarSetControls(arena, id, new N.RSCarControls
					{
						Throttle = c.Throttle, Steer = c.Steer, Pitch = c.Pitch, Yaw = c.Yaw, Roll = c.Roll,
						Jump = c.Jump ? 1 : 0, Boost = c.Boost ? 1 : 0, Handbrake = c.Handbrake ? 1 : 0,
					});
					N.ArenaStep(arena, 1);
				}
				// Dépassement = distance max APRÈS avoir approché la cible ; 0 si jamais approchée.
				return r;
			}
			finally
			{
				N.ArenaDestroy(arena);
			}
		}

		/// <summary>Ce que le paquet RLBot donnerait de cette voiture.</summary>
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
			car.IsSupersonic = car.Velocity.Length() >= 2200f;
		}

		// ------------------------------------------------------------------ rapport

		private static string Report(Result[] rs, ParkParams p, float timeout)
		{
			var sb = new StringBuilder();
			int ok = rs.Count(r => r.Parked);
			sb.AppendLine($"ParkBench : {rs.Length} scénarios, tolérances {p.PosTolerance:0} uu / {p.YawToleranceDeg:0}° / < {p.StopSpeed:0} uu/s tenus {HoldTime:0.00} s, timeout {timeout:0} s");
			sb.AppendLine($"GARÉS : {ok}/{rs.Length} ({100.0 * ok / rs.Length:0.0} %)   temps médian {Pct(rs, 0.5)}   p90 {Pct(rs, 0.9)}   dépassement médian {Med(rs.Where(r => r.Overshoot > 0).Select(r => r.Overshoot)):0} uu");
			sb.AppendLine();
			Group(sb, "cible", rs, r => r.Sc.TargetName);
			Group(sb, "vitesse de départ", rs, r => $"{r.Sc.StartSpeed:0}");
			Group(sb, "distance de départ", rs, r => $"{r.Sc.StartDist:0}");
			Group(sb, "relèvement (0 = derrière, sur la ligne)", rs, r => $"{r.Sc.Bearing:0}");
			Group(sb, "cap de départ", rs, r => r.Sc.Heading);

			var fails = rs.Where(r => !r.Parked).OrderByDescending(r => r.FinalDist + r.FinalYaw * 10f).Take(15).ToList();
			if (fails.Count > 0)
			{
				sb.AppendLine("Échecs (les pires) :");
				foreach (Result r in fails) sb.AppendLine("  " + Describe(r));
			}
			return sb.ToString();
		}

		private static void Group(StringBuilder sb, string title, Result[] rs, Func<Result, string> key)
		{
			sb.AppendLine(title);
			foreach (var g in rs.GroupBy(key).OrderBy(g => g.Key))
			{
				var a = g.ToArray();
				int ok = a.Count(r => r.Parked);
				sb.AppendLine($"  {g.Key,-12} {ok,4}/{a.Length,-4} {100.0 * ok / a.Length,5:0} %   médian {Pct(a, 0.5),6}   p90 {Pct(a, 0.9),6}");
			}
			sb.AppendLine();
		}

		/// <summary>Quantile du temps de garage parmi les scénarios garés.</summary>
		private static string Pct(IEnumerable<Result> rs, double q)
		{
			var t = rs.Where(r => r.Parked).Select(r => r.Time).OrderBy(x => x).ToArray();
			if (t.Length == 0) return "-";
			return t[Math.Min(t.Length - 1, (int)(q * t.Length))].ToString("0.00", CultureInfo.InvariantCulture) + "s";
		}

		private static float Med(IEnumerable<float> xs)
		{
			var a = xs.OrderBy(x => x).ToArray();
			return a.Length == 0 ? 0f : a[a.Length / 2];
		}

		private static string Describe(Result r) =>
			$"{r.Sc.Id,-36} {(r.Parked ? "GARÉ" : "ÉCHEC"),-5} t={r.Time:0.00}s  final : dist={r.FinalDist:0} cap={r.FinalYaw:0}° v={r.FinalSpeed:0}  dépassement={r.Overshoot:0}  boost={r.BoostUsed:0}";

		private static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
	}
}
