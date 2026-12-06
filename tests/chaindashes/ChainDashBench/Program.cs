using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using RedUtils;
using RedUtils.Math;

namespace ChainDash
{
	/// <summary>
	/// Banc chaindash hors jeu. Voir le skill /chaindash et tests/chaindashes/ChainDash/README.md.
	///
	/// <code>
	/// ChainDashBench eval   [--params F] [--only a,b] [--synthetic 32]
	/// ChainDashBench search [--iters 2000] [--seed 1] [--explore 0.25] [--save] [--params F] [--only ..] [--synthetic N]
	/// ChainDashBench trace  --id 7203 [--params F] [--baseline]
	/// options communes : --threads N, --out DIR, --long (scénarios allongés jusqu'au supersonique),
	/// --moving (départs lancés générés, ChainDash/scenarios_moving.json),
	/// --manual (départs écrits à la main, ChainDash/scenarios_manuels.json)
	/// </code>
	///
	/// Sorties dans ChainDash/bench/&lt;date&gt;_&lt;mode&gt;/. Les deux dernières lignes sont stables :
	/// <c>SCORE &lt;réglages&gt; BASELINE &lt;sans dash&gt;</c> puis <c>RESULTATS &lt;dossier&gt;</c>.
	/// </summary>
	internal static class Program
	{
		private static int Main(string[] args)
		{
			CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
			CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
			Console.OutputEncoding = Encoding.UTF8;

			var opt = Options.Parse(args);
			if (opt == null) return 2;

			if (!Sim.Init(out string error))
			{
				Console.WriteLine("[BENCH] " + error);
				return 3;
			}

			string dir = ParamsIO.FindChainDashDir();
			if (dir == null)
			{
				Console.WriteLine("[BENCH] ChainDash/scenarios.json introuvable (lancer ChainDash/extract_scenarios.py).");
				return 3;
			}

			string scenarioFile = Path.Combine(dir, opt.Manual ? "scenarios_manuels.json"
				: opt.Moving ? "scenarios_moving.json" : opt.Long ? "scenarios_long.json" : "scenarios.json");
			if (!File.Exists(scenarioFile))
			{
				Console.WriteLine($"[BENCH] {scenarioFile} introuvable (lancer ChainDash/{(opt.Manual ? "manual_to_bench.py" : opt.Moving ? "generate_moving.py" : "extend_scenarios.py")}).");
				return 3;
			}
			List<Scenario> scenarios = Scenario.Load(scenarioFile);
			// Départs lancés : le fichier est déjà fait de départs générés, pas de synth en plus.
			if ((opt.Moving || opt.Manual) && !opt.SyntheticGiven) opt.Synthetic = 0;
			if (opt.Synthetic > 0)
				scenarios.AddRange(Synthetic.Generate(opt.Synthetic, opt.SyntheticSeed, opt.Long ? Synthetic.LongExtra : 0f));
			if (opt.Only.Length > 0)
				scenarios = scenarios.FindAll(s => opt.Only.Any(o => s.Id.Contains(o) || s.Category == o));
			if (scenarios.Count == 0)
			{
				Console.WriteLine("[BENCH] aucun scénario après filtre.");
				return 3;
			}

			string paramsPath = opt.ParamsPath ?? Path.Combine(dir, "params.json");
			ChainDashParams start = ParamsIO.Load(paramsPath);
			string paramsSource = start != null ? paramsPath : "défauts du code (ChainDash.cs)";
			start ??= new ChainDashParams();

			string outDir = opt.OutDir ?? Path.Combine(dir, "bench", $"{DateTime.Now:yyyyMMdd_HHmmss}_{opt.Mode}");
			Directory.CreateDirectory(outDir);

			Console.WriteLine($"[BENCH] mode={opt.Mode}{(opt.Long ? " LONG" : "")}{(opt.Moving ? " LANCÉS" : "")}{(opt.Manual ? " MANUELS" : "")} scénarios={scenarios.Count} threads={opt.Threads} réglages={paramsSource}");

			return opt.Mode switch
			{
				"eval" => Eval(opt, scenarios, start, outDir),
				"search" => Search(opt, scenarios, start, paramsPath, outDir),
				"trace" => Trace(opt, scenarios, start, outDir),
				_ => 2,
			};
		}

		// ---------------------------------------------------------------- eval

		private static int Eval(Options opt, List<Scenario> scs, ChainDashParams p, string outDir)
		{
			var sw = Stopwatch.StartNew();
			ChainDashParams baseline = Baseline(p);
			var res = Sim.Evaluate(new[] { p, baseline }, scs, opt.Threads);
			sw.Stop();

			p.Save(Path.Combine(outDir, "params.json"));
			WriteResults(Path.Combine(outDir, "results.csv"), res[0].Runs, res[1].Runs);
			string summary = Summary(res[0], res[1], p, $"eval en {sw.Elapsed.TotalSeconds:0.0} s");
			File.WriteAllText(Path.Combine(outDir, "summary.txt"), summary);
			Console.Write(summary);
			Final(res[0].Score, res[1].Score, outDir);
			return 0;
		}

		// ---------------------------------------------------------------- search

		private static int Search(Options opt, List<Scenario> scs, ChainDashParams start, string paramsPath, string outDir)
		{
			var sw = Stopwatch.StartNew();
			var rng = new Random(opt.Seed);
			var ranges = ParamsIO.Searchable;

			var first = Sim.Evaluate(new[] { start, Baseline(start) }, scs, opt.Threads);
			ChainDashParams best = start.Clone();
			float bestScore = first[0].Score;
			float startScore = bestScore;
			float baseScore = first[1].Score;
			Console.WriteLine($"[SEARCH] départ {bestScore:0.0000}  baseline (sans dash) {baseScore:0.0000}");

			var log = new StringBuilder();
			log.AppendLine("iter,score,best," + string.Join(",", ranges.Select(r => r.Field.Name)));
			Log(log, 0, bestScore, bestScore, best);

			int batchSize = Math.Max(8, opt.Threads * 2);
			int done = 0, improvements = 0;
			while (done < opt.Iters)
			{
				var batch = new List<ChainDashParams>();
				for (int b = 0; b < batchSize && done + b < opt.Iters; b++)
				{
					float frac = (done + b) / (float)opt.Iters;
					if (frac < opt.Explore)
						batch.Add(RandomParams(rng, start));
					else
					{
						float k = (frac - opt.Explore) / MathF.Max(1e-6f, 1f - opt.Explore);
						batch.Add(Mutate(best, rng, 0.25f + (0.03f - 0.25f) * k));
					}
				}

				var res = Sim.Evaluate(batch, scs, opt.Threads);
				for (int i = 0; i < batch.Count; i++)
				{
					if (res[i].Score < bestScore)
					{
						bestScore = res[i].Score;
						best = batch[i].Clone();
						improvements++;
					}
					Log(log, done + i + 1, res[i].Score, bestScore, batch[i]);
				}
				done += batch.Count;
				Console.WriteLine($"[SEARCH] {done}/{opt.Iters}  meilleur {bestScore:0.0000}  ({improvements} améliorations, {sw.Elapsed.TotalSeconds:0} s)");
			}

			File.WriteAllText(Path.Combine(outDir, "search.csv"), log.ToString());
			best.Save(Path.Combine(outDir, "best_params.json"));
			start.Save(Path.Combine(outDir, "start_params.json"));

			var final = Sim.Evaluate(new[] { best, Baseline(best) }, scs, opt.Threads);
			WriteResults(Path.Combine(outDir, "results.csv"), final[0].Runs, final[1].Runs);
			string summary = Summary(final[0], final[1], best,
				$"search {opt.Iters} essais, graine {opt.Seed}, en {sw.Elapsed.TotalSeconds:0} s ; départ {startScore:0.0000} → meilleur {bestScore:0.0000}");

			if (opt.Save && bestScore < startScore)
			{
				best.Save(paramsPath);
				summary += $"Réglages ÉCRITS dans {paramsPath} (les précédents : start_params.json).\n";
			}
			else if (opt.Save)
				summary += "Aucune amélioration : params.json inchangé.\n";
			else
				summary += "params.json inchangé (--save pour l'écrire).\n";

			File.WriteAllText(Path.Combine(outDir, "summary.txt"), summary);
			Console.Write(summary);
			Final(final[0].Score, final[1].Score, outDir);
			return 0;
		}

		private static void Log(StringBuilder log, int iter, float score, float best, ChainDashParams p)
		{
			log.Append(iter).Append(',').Append(score.ToString("0.00000")).Append(',').Append(best.ToString("0.00000"));
			foreach (var (f, _) in ParamsIO.Searchable)
				log.Append(',').Append(((float)f.GetValue(p)).ToString("0.####"));
			log.AppendLine();
		}

		private static ChainDashParams RandomParams(Random rng, ChainDashParams template)
		{
			ChainDashParams p = template.Clone();
			foreach (var (f, r) in ParamsIO.Searchable)
				Set(p, f, r, r.Min + (float)rng.NextDouble() * (r.Max - r.Min));
			return p;
		}

		private static ChainDashParams Mutate(ChainDashParams src, Random rng, float sigma)
		{
			ChainDashParams p = src.Clone();
			var all = ParamsIO.Searchable;
			int n = 1 + rng.Next(3);
			for (int i = 0; i < n; i++)
			{
				var (f, r) = all[rng.Next(all.Count)];
				float v = (float)f.GetValue(p);
				float width = r.Max - r.Min;
				if (r.Integer && width <= 2f)
					v = rng.Next(2) == 0 ? r.Min : r.Max;     // drapeau / signe : bascule
				else
					v += Gaussian(rng) * sigma * width;
				Set(p, f, r, v);
			}
			return p;
		}

		private static void Set(ChainDashParams p, System.Reflection.FieldInfo f, ParamRange r, float v)
		{
			v = Utils.Cap(v, r.Min, r.Max);
			if (r.Integer) v = MathF.Round(v);
			f.SetValue(p, v);
		}

		private static float Gaussian(Random rng)
		{
			double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
			return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
		}

		// ---------------------------------------------------------------- trace

		private static int Trace(Options opt, List<Scenario> scs, ChainDashParams p, string outDir)
		{
			if (string.IsNullOrEmpty(opt.Id))
			{
				Console.WriteLine("[BENCH] trace : --id requis (sous-chaîne de l'id, ex. 7203).");
				return 2;
			}
			Scenario sc = scs.FirstOrDefault(s => s.Id.Contains(opt.Id));
			if (sc == null)
			{
				Console.WriteLine($"[BENCH] aucun scénario ne contient « {opt.Id} ».");
				return 2;
			}

			ChainDashParams used = opt.TraceBaseline ? Baseline(p) : p;
			var lines = new List<string> { Sim.TraceHeader };
			RunResult r = Sim.Run(sc, used, lines);
			string path = Path.Combine(outDir, $"trace_{sc.Id}{(opt.TraceBaseline ? "_baseline" : "")}.csv");
			File.WriteAllLines(path, lines);
			used.Save(Path.Combine(outDir, "params.json"));

			Console.WriteLine($"[TRACE] {sc.Id} {sc.Category} : {(r.Arrived ? "arrivé" : "TIMEOUT")} en {r.Time:0.000} s "
				+ $"(Titan {sc.RefTime:0.000}, idéal boost {sc.IdealBoost:0.000}) lat={r.Lateral:+0;-0} vArr={r.Speed:0} "
				+ $"dashes={r.Dashes} enchaînés={r.ChainedDashes} entrées={r.Entries} zMax={r.MaxZ:0} "
				+ $"supersonique={Tss(r.TimeToSupersonic)} (Titan {Tss(sc.RefTimeToSupersonic)})");
			Console.WriteLine($"[TRACE] {lines.Count - 1} ticks -> {path}");
			Final(r.Score, float.NaN, outDir);
			return 0;
		}

		// ---------------------------------------------------------------- sorties

		private static ChainDashParams Baseline(ChainDashParams p)
		{
			ChainDashParams b = p.Clone();
			b.Enabled = 0;
			return b;
		}

		private static void WriteResults(string path, RunResult[] cand, RunResult[] baseline)
		{
			static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
			var sb = new StringBuilder();
			sb.AppendLine("id,category,distance,v0,angle_deg,titan_time,ideal_boost,time,arrived,score,lateral,max_lateral,"
				+ "speed,titan_speed,boost_used,dashes,chained,entries,max_z,baseline_time,baseline_arrived,"
				+ "time_supersonic,titan_time_supersonic,baseline_time_supersonic");
			for (int i = 0; i < cand.Length; i++)
			{
				RunResult r = cand[i], b = baseline[i];
				Scenario s = r.Sc;
				sb.AppendLine(string.Join(",", s.Id, s.Category, F(s.Distance), F(s.V0), F(s.AngleToTarget), F(s.RefTime),
					F(s.IdealBoost), F(r.Time), r.Arrived ? 1 : 0, F(r.Score), F(r.Lateral), F(r.MaxLateral), F(r.Speed),
					F(s.RefSpeedAtTarget), F(r.BoostUsed), r.Dashes, r.ChainedDashes, r.Entries, F(r.MaxZ),
					F(b.Time), b.Arrived ? 1 : 0, F(r.TimeToSupersonic), F(s.RefTimeToSupersonic), F(b.TimeToSupersonic)));
			}
			File.WriteAllText(path, sb.ToString());
		}

		private static string Summary((float Score, RunResult[] Runs) cand, (float Score, RunResult[] Runs) baseline,
			ChainDashParams p, string header)
		{
			static string T(float v) => v.ToString("0.000", CultureInfo.InvariantCulture);
			var sb = new StringBuilder();
			sb.AppendLine($"[BENCH] {header}");
			sb.AppendLine($"[BENCH] réglages : {p.Describe()}");
			sb.AppendLine($"[BENCH] {"id",-18} {"cat",-7} {"titan",6} {"idéalB",6} {"sansDash",8} {"chain",6} {"vsTitan",8} {"dashes",7} {"vArr",5} {"lat",5} {"tSS",6} {"titSS",6}");
			for (int i = 0; i < cand.Runs.Length; i++)
			{
				RunResult r = cand.Runs[i], b = baseline.Runs[i];
				Scenario s = r.Sc;
				string vsTitan = !s.HasTitan ? "   -" : $"{(r.Time - s.RefTime) / s.RefTime * 100f:+0;-0}%";
				string t = r.Arrived ? T(r.Time) : "TIMEOUT";
				string bt = b.Arrived ? T(b.Time) : "TIMEOUT";
				sb.AppendLine($"[BENCH] {s.Id,-18} {s.Category,-7} {(!s.HasTitan ? "  -   " : T(s.RefTime)),6} {T(s.IdealBoost),6} {bt,8} {t,6} {vsTitan,8} "
					+ $"{r.ChainedDashes + "/" + r.Dashes,7} {r.Speed,5:0} {r.Lateral,5:+0;-0} {Tss(r.TimeToSupersonic),6} {Tss(s.RefTimeToSupersonic),6}");
			}
			foreach (var g in cand.Runs.GroupBy(r => r.Sc.Category))
			{
				var ok = g.Where(r => r.Arrived).ToList();
				string vsT = !g.First().Sc.HasTitan || ok.Count == 0 ? "" :
					$", écart moyen à Titan {ok.Average(r => (r.Time - r.Sc.RefTime) / r.Sc.RefTime * 100f):+0.0;-0.0}%, plus rapide que Titan {ok.Count(r => r.Time < r.Sc.RefTime)}/{g.Count()}";
				sb.AppendLine($"[BENCH] catégorie {g.Key} ({g.Count()}) : temps/idéalB moyen {g.Average(r => r.Time / r.Ref):0.000}{vsT}, "
					+ $"timeouts {g.Count(r => !r.Arrived)}");
				var ss = g.Where(r => !float.IsNaN(r.TimeToSupersonic)).ToList();
				var both = ss.Where(r => !float.IsNaN(r.Sc.RefTimeToSupersonic)).ToList();
				string ssVsT = both.Count == 0 ? "" :
					$", écart à Titan {both.Average(r => r.TimeToSupersonic - r.Sc.RefTimeToSupersonic):+0.000;-0.000} s ({both.Count} cas)";
				sb.AppendLine($"[BENCH]   supersonique atteint {ss.Count}/{g.Count()}, vitesse moyenne à l'arrivée {g.Average(r => r.Speed):0}{ssVsT}");
			}
			sb.AppendLine($"[BENCH] score (pondéré, jeu ×{Sim.Weight(new Scenario { Category = "jeu" }):0}) : {cand.Score:0.0000}   sans dash : {baseline.Score:0.0000}");
			return sb.ToString();
		}

		private static string Tss(float t) => float.IsNaN(t) ? "-" : t.ToString("0.000", CultureInfo.InvariantCulture);

		private static void Final(float score, float baseline, string outDir)
		{
			Console.WriteLine(float.IsNaN(baseline)
				? $"SCORE {score:0.0000}"
				: $"SCORE {score:0.0000} BASELINE {baseline:0.0000}");
			Console.WriteLine($"RESULTATS {outDir}");
		}

		// ---------------------------------------------------------------- options

		private sealed class Options
		{
			public string Mode = "eval";
			public string ParamsPath, OutDir, Id;
			public string[] Only = Array.Empty<string>();
			public int Iters = 2000, Seed = 1, Threads = Environment.ProcessorCount, Synthetic = 32, SyntheticSeed = 12345;
			public float Explore = 0.25f;
			public bool Save, TraceBaseline, Long, Moving, Manual, SyntheticGiven;

			public static Options Parse(string[] args)
			{
				var o = new Options();
				int i = 0;
				if (args.Length > 0 && !args[0].StartsWith("--"))
					o.Mode = args[i++].ToLowerInvariant();
				if (o.Mode is not ("eval" or "search" or "trace"))
				{
					Usage();
					return null;
				}
				try
				{
					for (; i < args.Length; i++)
					{
						switch (args[i])
						{
							case "--params": o.ParamsPath = args[++i]; break;
							case "--out": o.OutDir = args[++i]; break;
							case "--only": o.Only = args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries); break;
							case "--iters": o.Iters = int.Parse(args[++i]); break;
							case "--seed": o.Seed = int.Parse(args[++i]); break;
							case "--threads": o.Threads = Math.Max(1, int.Parse(args[++i])); break;
							case "--ctl-every": Sim.CtlEvery = Math.Max(1, int.Parse(args[++i])); break;
							case "--delay": Sim.ExtraDelay = Math.Max(0, int.Parse(args[++i])); break;
							case "--start-dz": Sim.StartDz = float.Parse(args[++i], CultureInfo.InvariantCulture); break;
							case "--start-dvz": Sim.StartDvz = float.Parse(args[++i], CultureInfo.InvariantCulture); break;
							case "--start-dv": Sim.StartDv = float.Parse(args[++i], CultureInfo.InvariantCulture); break;
							case "--min-contact": Sim.MinContact = Math.Max(1, int.Parse(args[++i])); break;
							case "--explore": o.Explore = Utils.Cap(float.Parse(args[++i], CultureInfo.InvariantCulture), 0f, 1f); break;
							case "--synthetic": o.Synthetic = int.Parse(args[++i]); o.SyntheticGiven = true; break;
							case "--synthetic-seed": o.SyntheticSeed = int.Parse(args[++i]); break;
							case "--id": o.Id = args[++i]; break;
							case "--save": o.Save = true; break;
							case "--baseline": o.TraceBaseline = true; break;
							case "--long": o.Long = true; break;
							case "--moving": o.Moving = true; break;
							case "--manual": o.Manual = true; break;
							case "--help": case "-h": Usage(); return null;
							default: Console.WriteLine($"option inconnue : {args[i]}"); Usage(); return null;
						}
					}
				}
				catch (Exception e) when (e is IndexOutOfRangeException or FormatException)
				{
					Usage();
					return null;
				}
				return o;
			}

			private static void Usage()
			{
				Console.WriteLine(
@"ChainDashBench <eval|search|trace> [options]
  eval    : joue les réglages (ChainDash/params.json, sinon défauts) et la ligne de base sans dash.
  search  : cherche de meilleurs réglages (exploration aléatoire puis mutations autour du meilleur).
  trace   : un scénario, une ligne CSV par tick (--id requis).
Options :
  --params F         réglages de départ (défaut ChainDash/params.json)
  --only a,b         filtre : sous-chaîne d'id ou catégorie (jeu, kickoff, synth)
  --synthetic N      départs générés en plus (catégorie synth, référence = idéal boost ; défaut 32, 0 = aucun)
  --synthetic-seed S graine des départs générés (défaut 12345)
  --iters N          essais de la recherche (défaut 2000)
  --seed S           graine de la recherche (défaut 1)
  --explore F        part d'exploration aléatoire (défaut 0.25)
  --save             search : écrit le meilleur dans ChainDash/params.json s'il bat le départ
  --id X             trace : scénario dont l'id contient X
  --baseline         trace : la ligne de base (sans dash) au lieu des réglages
  --long             scénarios allongés jusqu'au supersonique : ChainDash/scenarios_long.json
                     (extend_scenarios.py) et départs générés plus longs de 1500 uu. Score non
                     comparable au banc normal ; colonnes tSS = instant où l'on atteint 2200 uu/s
  --moving           départs lancés générés : ChainDash/scenarios_moving.json (generate_moving.py ;
                     400-2250 uu/s, au sol, en atterrissage, en rebond, glissade, cible à ±40°),
                     sans départs synth en plus sauf --synthetic N
  --manual           départs écrits à la main : ChainDash/scenarios_manuels.json, converti de
                     state_setting_chaindash.py par ChainDash/manual_to_bench.py ; sans synth
  --threads N        défaut : nombre de cœurs
  --ctl-every N      le contrôleur ne tourne qu'un tick sur N, entrées tenues entre-temps (2 = bot à 60 Hz)
  --delay K          les entrées s'appliquent K ticks plus tard (latence du jeu ; défaut 0)
  --start-dz Z / --start-dvz V / --start-dv S
                     perturbe le départ (hauteur, vitesse verticale, vitesse au sol), comme en jeu
                     après le state setting ; défaut 0
  --min-contact N    « comme en jeu » : un contact de moins de N ticks ne rend pas le dodge (2 = jeu)
  --out DIR          dossier de sortie (défaut ChainDash/bench/<date>_<mode>)");
			}
		}
	}

	/// <summary>
	/// Départs générés, pour ne pas sur-ajuster les réglages sur 3 cas de jeu ouvert. Voiture au
	/// sol, à plat, lancée dans l'axe de son nez ; cible devant, décalée d'un angle. Pas de temps
	/// de Titan : la référence est l'idéal en ligne droite avec boost (même modèle que
	/// extract_scenarios.py).
	/// </summary>
	internal static class Synthetic
	{
		/// <summary>Allongement (uu) des départs générés avec <c>--long</c>, comme extend_scenarios.py.</summary>
		public const float LongExtra = 1500f;

		/// <param name="extra">Distance ajoutée à chaque départ (0 = banc normal, mêmes cas qu'avant).</param>
		public static List<Scenario> Generate(int count, int seed, float extra = 0f)
		{
			var rng = new Random(seed);
			var list = new List<Scenario>();
			while (list.Count < count)
			{
				float yaw = (float)(rng.NextDouble() * 2 * Math.PI);
				float v0 = (float)rng.NextDouble() * 1800f;
				float angle = ((float)rng.NextDouble() * 60f - 30f) * MathF.PI / 180f;
				float dist = 500f + (float)rng.NextDouble() * 1000f + extra;
				float boost = 20f + (float)rng.NextDouble() * 80f;
				Vec3 start = new Vec3((float)rng.NextDouble() * 5000f - 2500f, (float)rng.NextDouble() * 7000f - 3500f, 17.01f);
				Vec3 fwd = new Vec3(MathF.Cos(yaw), MathF.Sin(yaw), 0f);
				Vec3 toT = new Vec3(MathF.Cos(yaw + angle), MathF.Sin(yaw + angle), 0f);
				Vec3 target = start + toT * dist;
				if (MathF.Abs(target.x) > 3500f || MathF.Abs(target.y) > 4500f)
					continue;

				float ideal = IdealTime(dist, v0, boost, true);
				var sc = new Scenario
				{
					Id = $"synth-{list.Count:00}",
					Category = "synth",
					StartLocation = start,
					StartVelocity = fwd * v0,
					StartRotation = new Vec3(0f, yaw, 0f),
					StartAngularVelocity = Vec3.Zero,
					StartBoost = boost,
					Target = target,
					RefTime = ideal,
					IdealBoost = ideal,
					IdealNoBoost = IdealTime(dist, v0, boost, false),
					Distance = dist,
					V0 = v0,
					AngleToTarget = angle * 180f / MathF.PI,
				};
				sc.ComputeChord();
				list.Add(sc);
			}
			return list;
		}

		/// <summary>Portage exact de straight_line_time (extract_scenarios.py).</summary>
		public static float IdealTime(float distance, float v0, float boost, bool useBoost)
		{
			const double tick = 1.0 / 120.0;
			double v = v0, x = 0, t = 0, b = boost;
			while (x < distance && t < 10.0)
			{
				double a = v < 1400.0 ? 1600.0 - v * (1600.0 - 160.0) / 1400.0
					: v < 1410.0 ? 160.0 - (v - 1400.0) * 16.0 : 0.0;
				if (useBoost && b > 0)
				{
					a += 991.667;
					b -= 33.3 * tick;
				}
				double vNew = Math.Min(2300.0, v + a * tick);
				double step = (v + vNew) / 2.0 * tick;
				if (x + step >= distance)
					return (float)(t + tick * (distance - x) / Math.Max(step, 1e-9));
				x += step;
				v = vNew;
				t += tick;
			}
			return (float)t;
		}
	}
}
