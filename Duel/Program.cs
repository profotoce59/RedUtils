using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Duel
{
	/// <summary>
	/// Banc de duel : ancienne version (le champion) contre nouvelle (le candidat), sans le jeu, sur
	/// RocketGPU (CUDA ou CPU), plusieurs matchs en parallèle. Voir Duel/README.md.
	///
	/// <para><b>Test séquentiel par vagues.</b> Une vague = <c>--wave</c> matchs joués ensemble, moitié
	/// avec le candidat en bleu, moitié en orange, en paires de même engagement. Après chaque vague on
	/// évalue : on s'arrête dès que l'écart est significatif, ou que la précision visée est atteinte
	/// (l'écart, s'il existe, est plus petit que <c>--precision</c>), ou que le plafond de matchs / de
	/// temps est atteint. Plus de matchs = verdict plus sûr ; l'arrêt anticipé évite d'en jouer
	/// quand ce n'est pas nécessaire.</para>
	/// </summary>
	public static class Program
	{
		public sealed class Options
		{
			public string OldDir, NewDir, OldLabel, NewLabel;
			public int MinMatches = 10, MaxMatches = 40, Wave = 10, Parallel = 10;
			public int Threads = Math.Max(1, Environment.ProcessorCount - 1);
			public int TeamSize = 2;
			public float Duration = 300f, Countdown = 3f, MaxOvertime = 120f;
			public bool Overtime, BotLogs;
			public string Backend = "cuda", MeshDir, OutDir, BotName = "MyBot";
			public ulong? Seed;
			public float MaxSpeed;
			public double Precision = 0.30;     // demi-largeur d'IC95 visée, en buts/match
			public double MaxMinutes;            // 0 = pas de budget temps
			public string Accept = "better";     // better | noninferior
			public string NectoModel, NectoPython, NectoServer;   // adversaire Necto à la place de --old
			public double Margin = 0.20;         // marge de non-infériorité, en buts/match
		}

		private static TextWriter Out;

		public static int Main(string[] args)
		{
			Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
			Options o;
			try { o = Parse(args); }
			catch (Exception e) when (e is ArgumentException or FormatException)
			{
				Out.WriteLine("Erreur : " + e.Message);
				Out.WriteLine();
				Out.WriteLine(Usage);
				return 2;
			}
			if (o == null) { Out.WriteLine(Usage); return 0; }

			try { return Run(o); }
			catch (Exception e)
			{
				Out.WriteLine("ÉCHEC : " + e);
				return 1;
			}
		}

		private const string Usage =
@"Duel — champion (ancienne) contre candidat (nouvelle), sans le jeu, sur RocketGPU.

  Duel --old <dossier Bot.dll> --new <dossier Bot.dll> [options]

 Validation (test séquentiel par vagues)
  --wave N           matchs par vague, pair : N/2 candidat en bleu, N/2 en orange (défaut 10)
  --min-matches N    jamais de verdict avant N matchs (défaut 10)
  --max-matches N    plafond (défaut 40)
  --matches N        nombre FIXE de matchs (= --min-matches N --max-matches N)
  --precision P      arrêt quand la demi-largeur de l'IC95 <= P buts/match (défaut 0.30)
  --max-minutes M    budget temps : pas de nouvelle vague qui finirait au-delà (défaut : aucun)
  --accept A         better (défaut) : promu si significativement meilleur
                     noninferior : promu si pas pire de plus de --margin (refactor, correctif)
  --margin M         marge de non-infériorité en buts/match (défaut 0.20)

 Match
  --parallel N       arènes simultanées dans le BatchSim (défaut 10)
  --threads N        threads pour faire jouer les bots (défaut : cœurs - 1)
  --team-size N      1, 2 ou 3 voitures par équipe (défaut 2)
  --duration S       durée réglementaire en secondes (défaut 300)
  --overtime         prolongation but en or en cas d'égalité (défaut : match nul)
  --max-overtime S   plafond de la prolongation (défaut 120)
  --countdown S      compte à rebours avant chaque engagement (défaut 3)

 Divers
  --old-label / --new-label  noms affichés
  --backend B        cuda | cpu (défaut cuda)
  --seed N           graine des engagements (défaut : aléatoire, affichée)
  --meshes DIR       dossier contenant soccar/*.cmf
  --out DIR          dossier des résultats (défaut duel-results/<date>)
  --bot-name NAME    nom de la 1re voiture de chaque équipe (défaut MyBot)
  --bot-logs         garder la sortie console des bots (out/bots.log)
  --max-speed X      plafonner à X fois le temps réel (0 = sans limite)

 Adversaire Necto (à la place de --old)
  --necto-model F    necto-model.pt (RLBotPack)
  --necto-python F   python.exe avec torch (celui de RLBotGUI)
  --necto-server F   Duel/necto/necto_server.py";

		private static Options Parse(string[] args)
		{
			var o = new Options();
			if (args.Length == 0) return null;
			for (int i = 0; i < args.Length; i++)
			{
				string a = args[i];
				string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"valeur manquante après {a}");
				int Int() => int.Parse(Next(), CultureInfo.InvariantCulture);
				float Flt() => float.Parse(Next(), CultureInfo.InvariantCulture);
				double Dbl() => double.Parse(Next(), CultureInfo.InvariantCulture);
				switch (a)
				{
					case "--old": o.OldDir = Next(); break;
					case "--new": o.NewDir = Next(); break;
					case "--old-label": o.OldLabel = Next(); break;
					case "--new-label": o.NewLabel = Next(); break;
					case "--matches": o.MinMatches = o.MaxMatches = Int(); break;
					case "--min-matches": o.MinMatches = Int(); break;
					case "--max-matches": o.MaxMatches = Int(); break;
					case "--wave": o.Wave = Int(); break;
					case "--precision": o.Precision = Dbl(); break;
					case "--max-minutes": o.MaxMinutes = Dbl(); break;
					case "--accept": o.Accept = Next().ToLowerInvariant(); break;
					case "--margin": o.Margin = Dbl(); break;
					case "--parallel": o.Parallel = Int(); break;
					case "--threads": o.Threads = Int(); break;
					case "--team-size": o.TeamSize = Int(); break;
					case "--duration": o.Duration = Flt(); break;
					case "--overtime": o.Overtime = true; break;
					case "--max-overtime": o.MaxOvertime = Flt(); break;
					case "--countdown": o.Countdown = Flt(); break;
					case "--backend": o.Backend = Next().ToLowerInvariant(); break;
					case "--seed": o.Seed = ulong.Parse(Next(), CultureInfo.InvariantCulture); break;
					case "--meshes": o.MeshDir = Next(); break;
					case "--out": o.OutDir = Next(); break;
					case "--bot-name": o.BotName = Next(); break;
					case "--bot-logs": o.BotLogs = true; break;
					case "--max-speed": o.MaxSpeed = Flt(); break;
					case "--necto-model": o.NectoModel = Next(); break;
					case "--necto-python": o.NectoPython = Next(); break;
					case "--necto-server": o.NectoServer = Next(); break;
					case "-h": case "--help": return null;
					default: throw new ArgumentException($"option inconnue : {a}");
				}
			}
			if ((o.OldDir == null && o.NectoModel == null) || o.NewDir == null) throw new ArgumentException("--new et (--old ou --necto-model) sont obligatoires");
			if (o.NectoModel != null && (o.NectoPython == null || o.NectoServer == null)) throw new ArgumentException("--necto-model demande --necto-python et --necto-server");
			if (o.TeamSize < 1 || o.TeamSize > 3) throw new ArgumentException("--team-size : 1 à 3");
			if (o.Backend != "cuda" && o.Backend != "cpu") throw new ArgumentException("--backend : cuda ou cpu");
			if (o.Accept != "better" && o.Accept != "noninferior") throw new ArgumentException("--accept : better ou noninferior");
			if (o.Wave < 2 || o.Parallel < 1 || o.Threads < 1) throw new ArgumentException("--wave >= 2, --parallel et --threads >= 1");
			if (o.MinMatches < 2 || o.MaxMatches < o.MinMatches) throw new ArgumentException("il faut 2 <= --min-matches <= --max-matches");
			// Paires complètes partout : moitié candidat en bleu, moitié en orange.
			o.Wave += o.Wave % 2;
			o.MinMatches += o.MinMatches % 2;
			o.MaxMatches += o.MaxMatches % 2;
			return o;
		}

		private static int Run(Options o)
		{
			ulong seed = o.Seed ?? (ulong)DateTime.UtcNow.Ticks;
			string outDir = Path.GetFullPath(o.OutDir ?? Path.Combine(FindRepoRoot() ?? Environment.CurrentDirectory,
				"duel-results", DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)));
			Directory.CreateDirectory(outDir);

			// --- environnement des bots, AVANT tout chargement ---
			string meshDir = Paths.ResolveMeshDir(o.MeshDir)
				?? throw new InvalidOperationException("meshes introuvables : --meshes <dossier contenant soccar/>, ou native/build-native.ps1.");
			// Lu par RocketSimArena.ResolveMeshDir dans chaque bot (sa propre RocketGPUC.dll).
			Environment.SetEnvironmentVariable("ROCKETGPU_COLLISION_MESH_DIR", meshDir);
			// ShotWatcher écrit sinon dans le dépôt (à côté de Bot.sln, trouvé en remontant).
			Environment.SetEnvironmentVariable("SHOT_WATCHER_FILE", Path.Combine(outDir, "shot_captures.jsonl"));

			// Les bots écrivent beaucoup sur la console : on la coupe (ou on la détourne).
			TextWriter botLog = o.BotLogs
				? TextWriter.Synchronized(new StreamWriter(Path.Combine(outDir, "bots.log")) { AutoFlush = false })
				: TextWriter.Null;
			Console.SetOut(botLog);

			string baseDir = AppContext.BaseDirectory;
			CoreStub.Install(Path.Combine(baseDir, "RLBotCoreStub.dll"));
			if (PredictionNative.Init(meshDir) != 0)
				throw new InvalidOperationException("RocketGPUC (prédiction) : initialisation impossible, voir stderr.");

			bool necto = o.NectoModel != null;
			var oldV = necto ? null : new BotVersion(o.OldLabel ?? Label(o.OldDir), o.OldDir);
			var newV = new BotVersion(o.NewLabel ?? Label(o.NewDir), o.NewDir);
			string oldLabel = necto ? "Necto" : oldV.Label;
			string oppName = necto ? "Necto" : "champion";
			Out.WriteLine(necto ? $"adversaire : Necto  ({o.NectoModel})" : $"champion  (ancienne) : {oldV.Label}  ({oldV.Dir})");
			Out.WriteLine($"candidat  (nouvelle) : {newV.Label}  ({newV.Dir})");

			int envs = Math.Min(o.Parallel, o.Wave);
			int k = o.TeamSize, n = 2 * k;
			int[] teams = Enumerable.Range(0, n).Select(i => i < k ? 0 : 1).ToArray();
			string lib = Path.Combine(baseDir, o.Backend, "RocketGPUBatch.dll");
			if (!File.Exists(lib))
				throw new FileNotFoundException($"{lib} absent : construire RocketGPUBatch ({o.Backend}) avec native/build-native.ps1, puis rebuilder Duel.");

			using var sim = new BatchSim(lib, meshDir, envs, n, teams, seed);
			using NectoBridge nectoNet = necto
				? new NectoBridge(o.NectoPython, o.NectoServer, o.NectoModel, n, Path.Combine(outDir, "necto.log"))
				: null;
			string backend = sim.IsCuda ? "CUDA" : "CPU";
			Out.WriteLine($"RocketGPU {backend} : {envs} arènes de {k}v{k}, vagues de {o.Wave} matchs, " +
				$"{o.MinMatches} à {o.MaxMatches} matchs, précision visée ±{o.Precision.ToString("0.00", CultureInfo.InvariantCulture)} but/match, graine {seed}");

			MatchRules rules = BuildRules(sim, o);

			var pending = new Queue<(int id, int pair, bool oldBlue, ulong kseed)>();
			int scheduled = 0;
			void ScheduleWave()
			{
				// Paires (champion en bleu, puis en orange) sur la même graine d'engagement.
				for (int j = 0; j < o.Wave && scheduled < o.MaxMatches; j++, scheduled++)
				{
					int pair = scheduled / 2;
					pending.Enqueue((scheduled, pair, scheduled % 2 == 0, Match.Mix(seed ^ (ulong)(pair + 1) * 0x9E3779B97F4A7C15UL)));
				}
			}

			var slots = new Match[envs];
			var results = new List<MatchResult>();
			var oldStats = new SideStats();
			var newStats = new SideStats();
			long recomputes = 0;
			int nectoKickoffs = 0;
			double simSeconds = 0;

			var cars = new RGBCar[envs * n];
			var balls = new RGBBall[envs];
			var envStates = new RGBEnv[envs];
			var pads = new RGBPad[envs * sim.PadsPerEnv];
			var controls = new RGBControls[envs * n];
			var events = new MatchEvent[envs];
			var goalMask = new int[envs];
			var newMask = new int[envs];
			var goalSeeds = new ulong[envs];
			var newSeeds = new ulong[envs];

			bool StartNext(int e)
			{
				if (pending.Count == 0) { slots[e] = null; return false; }
				var (id, pair, oldBlue, kseed) = pending.Dequeue();
				slots[e] = new Match(id, pair, e, oldBlue, kseed, oldV, newV, rules);
				newMask[e] = 1;
				newSeeds[e] = slots[e].NextKickoffSeed();
				slots[e].OnKickoffReset();
				return true;
			}

			void Finish(int e)
			{
				Match m = slots[e];
				results.Add(new MatchResult
				{
					Id = m.Id, PairId = m.PairId, OldIsBlue = m.OldIsBlue,
					GoalsOld = m.GoalsOld, GoalsNew = m.GoalsNew, Overtime = m.WentToOvertime,
					SimSeconds = m.SimSeconds, Kickoffs = m.Kickoffs, PredictionRecomputes = m.PredictionRecomputes,
					ErrorsOld = m.Old?.Errors ?? 0, ErrorsNew = m.New.Errors,
					KickoffSeed = m.KickoffSeed.ToString(CultureInfo.InvariantCulture),
				});
				if (m.Old != null) oldStats.Add(m.Old);
				if (m.Necto != null) nectoKickoffs += m.Necto.KickoffsTaken;
				newStats.Add(m.New);
				recomputes += m.PredictionRecomputes;
				simSeconds += m.SimSeconds;
				Out.WriteLine($"  match {m.Id,3} (paire {m.PairId,3}, candidat en {(m.OldIsBlue ? "orange" : "bleu  ")}) : " +
					$"candidat {m.GoalsNew} – {m.GoalsOld} {oppName}{(m.WentToOvertime ? "  (prol.)" : "")}" +
					$"{((m.Old?.Errors ?? 0) + m.New.Errors > 0 ? $"  erreurs {oppName}/candidat {m.Old?.Errors ?? 0}/{m.New.Errors}" : "")}");
				m.Dispose();
				slots[e] = null;
			}

			var wall = Stopwatch.StartNew();
			var progress = Stopwatch.StartNew();
			var parallel = new ParallelOptions { MaxDegreeOfParallelism = o.Threads };
			long tick = 0;
			bool padsChecked = false;
			int waveIndex = 0;
			var waveLog = new List<object>();
			Summary summary;
			string stopReason;

			while (true)
			{
				// ================= une vague =================
				ScheduleWave();
				waveIndex++;
				double waveStart = wall.Elapsed.TotalSeconds;
				Out.WriteLine($"--- vague {waveIndex} : matchs {results.Count} à {scheduled - 1} ---");

				for (int e = 0; e < envs; e++) StartNext(e);
				sim.ResetKickoff(newMask, rules.CountdownTicks, keepPads: false, resetScore: true, seeds: newSeeds);
				Array.Clear(newMask);
				Array.Clear(controls);
				sim.SetControls(controls);
				sim.Step(1);
				tick++;

				if (!padsChecked)
				{
					sim.GetState(null, null, null, pads);
					CheckPadLayout(pads, sim.PadsPerEnv, rules);
					padsChecked = true;
				}

				while (slots.Any(s => s != null))
				{
					sim.GetState(cars, balls, envStates, pads);

					System.Threading.Tasks.Parallel.For(0, envs, parallel, e =>
					{
						Match m = slots[e];
						if (m == null)
						{
							for (int i = 0; i < n; i++) controls[e * n + i] = default;
							events[e] = MatchEvent.None;
							return;
						}
						events[e] = m.Tick(new ReadOnlySpan<RGBCar>(cars, e * n, n), balls[e], envStates[e],
							new ReadOnlySpan<RGBPad>(pads, e * sim.PadsPerEnv, sim.PadsPerEnv), controls, e * n);
					});
					// Necto : réseau sur les observations de ce tick, puis ses commandes (avant la gestion des
					// buts / fins de match, qui libère les slots).
					nectoNet?.Step(slots, controls, n);

					bool anyGoal = false, anyNew = false;
					for (int e = 0; e < envs; e++)
					{
						switch (events[e])
						{
							case MatchEvent.Goal:
								goalMask[e] = 1;
								goalSeeds[e] = slots[e].NextKickoffSeed();
								slots[e].OnKickoffReset();
								anyGoal = true;
								break;
							case MatchEvent.End:
								Finish(e);
								anyNew |= StartNext(e);   // vague plus grande que --parallel
								break;
						}
					}
					// Après un but : pads et minuteries gardés, comme dans le jeu. Nouveau match : tout neuf.
					if (anyGoal)
					{
						sim.ResetKickoff(goalMask, rules.CountdownTicks, keepPads: true, resetScore: false, seeds: goalSeeds);
						Array.Clear(goalMask);
					}
					if (anyNew)
					{
						sim.ResetKickoff(newMask, rules.CountdownTicks, keepPads: false, resetScore: true, seeds: newSeeds);
						Array.Clear(newMask);
					}

					sim.SetControls(controls);
					sim.Step(1);
					tick++;

					if (o.MaxSpeed > 0)
					{
						double target = tick / 120.0 / o.MaxSpeed;
						double ahead = target - wall.Elapsed.TotalSeconds;
						if (ahead > 0.001) Thread.Sleep(TimeSpan.FromSeconds(ahead));
					}
					if (progress.Elapsed.TotalSeconds >= 10)
					{
						progress.Restart();
						Out.WriteLine(string.Format(CultureInfo.InvariantCulture,
							"  … {0} matchs terminés, {1} en cours, {2} en attente — {3:0.0}x temps réel par arène",
							results.Count, slots.Count(s => s != null), pending.Count, tick / 120.0 / wall.Elapsed.TotalSeconds));
					}
				}

				// ================= évaluation =================
				double waveSeconds = wall.Elapsed.TotalSeconds - waveStart;
				bool canStop = results.Count >= o.MinMatches;
				bool atCap = scheduled >= o.MaxMatches;
				bool outOfTime = o.MaxMinutes > 0 && wall.Elapsed.TotalSeconds + waveSeconds > o.MaxMinutes * 60;

				// Regard intermédiaire : seuil à 99 % (on regarde plusieurs fois, il faut payer ces
				// regards). Regard final (plafond, budget, précision atteinte) : 95 %.
				Summary interim = Summary.Compute(results, o, interim: true);
				Out.WriteLine(string.Format(CultureInfo.InvariantCulture,
					"  bilan après {0} matchs : écart {1:+0.00;-0.00;0.00} but/match, IC95 ±{2:0.00} (visé ±{3:0.00}), z = {4:0.00}",
					results.Count, interim.MeanGoalDiff, interim.HalfWidth95, o.Precision, interim.Z));
				waveLog.Add(new
				{
					wave = waveIndex, matches = results.Count, meanGoalDiff = interim.MeanGoalDiff,
					halfWidth95 = interim.HalfWidth95, z = interim.Z, seconds = waveSeconds,
				});

				if (canStop && interim.Significant)
				{
					summary = interim;
					stopReason = "écart significatif (seuil intermédiaire 99 %)";
					break;
				}
				if (canStop && interim.HalfWidth95 <= o.Precision) { stopReason = "précision atteinte"; }
				else if (atCap) { stopReason = "plafond de matchs atteint"; }
				else if (canStop && outOfTime) { stopReason = "budget temps : la vague suivante le dépasserait"; }
				else continue;

				summary = Summary.Compute(results, o, interim: false);
				break;
			}

			summary.StopReason = stopReason;
			summary.Waves = waveIndex;

			// --- rapport ---
			botLog.Flush();
			string text = summary.Format(oldLabel, newV.Label, oldStats, newStats, wall.Elapsed.TotalSeconds,
				simSeconds, recomputes, backend);
			Out.Write(text);
			File.WriteAllText(Path.Combine(outDir, "summary.txt"), text);

			var report = new
			{
				oldVersion = new { label = oldLabel, dir = necto ? o.NectoModel : oldV.Dir },
				newVersion = new { label = newV.Label, dir = newV.Dir },
				options = new
				{
					o.MinMatches, o.MaxMatches, o.Wave, o.Precision, o.MaxMinutes, o.Accept, o.Margin,
					o.Parallel, o.Threads, o.TeamSize, o.Duration, o.Overtime, o.MaxOvertime,
					o.Countdown, backend, seed = seed.ToString(CultureInfo.InvariantCulture), o.BotName,
				},
				summary,
				waves = waveLog,
				cost = new
				{
					oldMeanCallMs = oldStats.MeanCallMs, oldMaxCallMs = oldStats.MaxCallMs, oldErrors = oldStats.Errors, oldFirstError = oldStats.FirstError,
					newMeanCallMs = newStats.MeanCallMs, newMaxCallMs = newStats.MaxCallMs, newErrors = newStats.Errors, newFirstError = newStats.FirstError,
					wallSeconds = wall.Elapsed.TotalSeconds, simSeconds, predictionRecomputes = recomputes,
				},
				matches = results.OrderBy(r => r.Id),
			};
			File.WriteAllText(Path.Combine(outDir, "results.json"), JsonSerializer.Serialize(report,
				new JsonSerializerOptions
				{
					WriteIndented = true,
					// IC infinis quand il n'y a qu'une paire.
					NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
				}));
			if (nectoNet != null)
			{
				string nl = string.Format(CultureInfo.InvariantCulture,
					"Necto : {0} appels du réseau, {1} décisions, {2:0.0} s de calcul ; {3} engagements codés en dur pris\n",
					nectoNet.Calls, nectoNet.Inferences, nectoNet.Seconds, nectoKickoffs);
				Out.Write(nl);
				File.AppendAllText(Path.Combine(outDir, "summary.txt"), nl);
			}
			Out.WriteLine($"résultats : {outDir}");
			// Lignes stables, lues par run-duel.ps1 et le skill.
			Out.WriteLine($"verdict : {summary.VerdictCode}");
			Out.WriteLine($"decision : {summary.Decision}");
			return 0;
		}

		/// <summary>Pads dans l'ordre RLBot (tri y puis x, celui de FieldInfo dans le jeu) et FieldInfo.</summary>
		private static MatchRules BuildRules(BatchSim sim, Options o)
		{
			int p = sim.PadsPerEnv;
			var pos = new RGBVec3[p];
			var big = new int[p];
			int got = sim.PadLayout(pos, big);
			if (got != p)
				throw new InvalidOperationException($"disposition des pads : {got} lus pour {p} états.");

			int[] order = Enumerable.Range(0, p)
				.OrderBy(i => MathF.Round(pos[i].Y)).ThenBy(i => MathF.Round(pos[i].X)).ToArray();
			return new MatchRules
			{
				TeamSize = o.TeamSize,
				Duration = o.Duration,
				Overtime = o.Overtime,
				MaxOvertime = o.MaxOvertime,
				CountdownTicks = (int)MathF.Round(o.Countdown * 120f),
				BotName = o.BotName,
				PadOrder = order,
				PadRespawn = order.Select(i => big[i] != 0 ? 10f : 4f).ToArray(),
				PadBigRg = big,
				FieldInfo = Packets.BuildFieldInfo(order.Select(i => pos[i]).ToArray(), order.Select(i => big[i] != 0).ToArray()),
				PadPosRlbot = order.Select(i => pos[i]).ToArray(),
				PadBigRlbot = order.Select(i => big[i] != 0).ToArray(),
			};
		}

		/// <summary>La disposition par défaut doit décrire les pads dans l'ordre des états du BatchSim :
		/// on le vérifie sur les drapeaux « gros pad » plutôt que de le supposer.</summary>
		private static void CheckPadLayout(RGBPad[] pads, int perEnv, MatchRules rules)
		{
			for (int i = 0; i < perEnv; i++)
			{
				if ((pads[i].IsBig != 0) != (rules.PadBigRg[i] != 0))
					throw new InvalidOperationException(
						$"ordre des pads incohérent entre ArenaLayout et BatchSim (pad {i}) : la correspondance RLBot serait fausse.");
			}
			int bigCount = rules.PadBigRg.Count(b => b != 0);
			if (perEnv != 34 || bigCount != 6)
				throw new InvalidOperationException($"arène inattendue : {perEnv} pads dont {bigCount} gros (attendu 34 / 6).");
		}

		private static string Label(string dir)
		{
			var d = new DirectoryInfo(Path.GetFullPath(dir));
			// .../<version>/Bot/bin/Release/net10.0 -> <version>
			for (int i = 0; i < 5 && d != null; i++, d = d.Parent)
			{
				if (File.Exists(Path.Combine(d.FullName, "Bot.sln")) || File.Exists(Path.Combine(d.FullName, "duel-version.txt")))
					return d.Name;
			}
			return new DirectoryInfo(Path.GetFullPath(dir)).Name;
		}

		private static string FindRepoRoot()
		{
			var d = new DirectoryInfo(AppContext.BaseDirectory);
			for (int i = 0; i < 8 && d != null; i++, d = d.Parent)
				if (File.Exists(Path.Combine(d.FullName, "Bot.sln"))) return d.FullName;
			return null;
		}
	}
}
