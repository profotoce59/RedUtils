using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Duel
{
	public sealed class MatchResult
	{
		public int Id { get; set; }
		public int PairId { get; set; }
		public bool OldIsBlue { get; set; }
		public int GoalsOld { get; set; }
		public int GoalsNew { get; set; }
		public bool Overtime { get; set; }
		public float SimSeconds { get; set; }
		public int Kickoffs { get; set; }
		public long PredictionRecomputes { get; set; }
		public long ErrorsOld { get; set; }
		public long ErrorsNew { get; set; }
		public string KickoffSeed { get; set; }
	}

	public sealed class SideStats
	{
		public long Calls, Errors, Ticks;
		public double MaxCallMs;
		public string FirstError;

		public void Add(BotSide s)
		{
			Calls += s.Calls;
			Errors += s.Errors;
			Ticks += s.Ticks;
			MaxCallMs = Math.Max(MaxCallMs, s.MaxCallMs);
			FirstError ??= s.FirstError;
		}

		public double MeanCallMs => Calls == 0 ? 0 : Ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Calls;
	}

	/// <summary>
	/// Verdict statistique du duel champion (ancienne) / candidat (nouvelle).
	///
	/// <para><b>Unité indépendante : la paire.</b> Même graine d'engagement, côtés inversés :
	/// l'avantage d'un côté ou d'une position de départ s'annule dans la paire. La mesure est l'écart
	/// de buts moyen par match (candidat − champion) ; sa variance est estimée sur les paires.</para>
	///
	/// <para><b>Taux de variance retenu : la demi-largeur de l'IC95</b> de cet écart,
	/// t(0,975 ; paires−1) × écart-type des paires / √paires. C'est ce qu'on compare à
	/// <c>--precision</c> : sous ce seuil, un éventuel écart restant est plus petit que ce qu'on
	/// cherche à détecter, inutile de jouer plus.</para>
	///
	/// <para><b>Regards répétés.</b> On évalue après chaque vague. Regarder plusieurs fois au seuil
	/// 95 % gonflerait le risque de fausse victoire ; les regards intermédiaires exigent donc 99 %
	/// (t 0,995), seul le regard final (plafond, budget, précision atteinte) se contente de 95 %. Risque
	/// global de faux positif : de l'ordre de 5 à 7 % sur 4 vagues.</para>
	/// </summary>
	public sealed class Summary
	{
		public int Matches { get; set; }
		public int Pairs { get; set; }
		public int Waves { get; set; }
		public int WinsNew { get; set; }
		public int Draws { get; set; }
		public int WinsOld { get; set; }
		public int GoalsNew { get; set; }
		public int GoalsOld { get; set; }
		/// <summary>Écart de buts moyen par match, candidat − champion.</summary>
		public double MeanGoalDiff { get; set; }
		/// <summary>Écart-type de l'écart moyen d'une paire (la variance mesurée).</summary>
		public double PairSd { get; set; }
		public double StdError { get; set; }
		/// <summary>Demi-largeur de l'IC95 : la précision obtenue, comparée à --precision.</summary>
		public double HalfWidth95 { get; set; }
		/// <summary>Niveau de confiance du test qui a rendu le verdict (0,99 intermédiaire, 0,95 final).</summary>
		public double Confidence { get; set; }
		public double CiLow { get; set; }
		public double CiHigh { get; set; }
		public double Z { get; set; }
		public bool Significant { get; set; }
		/// <summary>Score (V + N/2) / matchs du candidat.</summary>
		public double ScoreRate { get; set; }
		public double Elo { get; set; }
		public string VerdictCode { get; set; }
		public string Verdict { get; set; }
		/// <summary>PROMOTE : le candidat devient champion. REJECT : le champion reste.</summary>
		public string Decision { get; set; }
		public string DecisionReason { get; set; }
		public string StopReason { get; set; }
		public string Accept { get; set; }
		public double Precision { get; set; }
		public double Margin { get; set; }
		/// <summary>Paires nécessaires pour trancher sur l'écart observé (alpha 5 %, puissance 80 %).</summary>
		public int? PairsNeeded { get; set; }
		/// <summary>Écart minimal détectable avec ces paires (alpha 5 %, puissance 80 %) :
		/// 2,8 × écart-type des paires / √paires. Ce que ce duel était capable de voir.</summary>
		public double Mde { get; set; }

		public static Summary Compute(IReadOnlyList<MatchResult> results, Program.Options o, bool interim)
		{
			var s = new Summary
			{
				Matches = results.Count, Accept = o.Accept, Precision = o.Precision, Margin = o.Margin,
				Confidence = interim ? 0.99 : 0.95,
			};
			foreach (MatchResult r in results)
			{
				s.GoalsNew += r.GoalsNew;
				s.GoalsOld += r.GoalsOld;
				if (r.GoalsNew > r.GoalsOld) s.WinsNew++;
				else if (r.GoalsNew < r.GoalsOld) s.WinsOld++;
				else s.Draws++;
			}

			var pairs = results.GroupBy(r => r.PairId).Select(g => g.ToList()).ToList();
			s.Pairs = pairs.Count;
			double[] diff = pairs.Select(p => p.Average(r => (double)(r.GoalsNew - r.GoalsOld))).ToArray();
			double[] score = pairs.Select(p => p.Average(r => r.GoalsNew > r.GoalsOld ? 1.0 : r.GoalsNew == r.GoalsOld ? 0.5 : 0.0)).ToArray();

			int n = diff.Length;
			s.MeanGoalDiff = n > 0 ? diff.Average() : 0;
			s.ScoreRate = n > 0 ? score.Average() : 0.5;
			s.Elo = EloOf(s.ScoreRate);

			if (n >= 2)
			{
				s.PairSd = Sd(diff);
				s.StdError = s.PairSd / Math.Sqrt(n);
				double t95 = TQuantile(n - 1, 0.975);
				double tUsed = interim ? TQuantile(n - 1, 0.995) : t95;
				s.HalfWidth95 = t95 * s.StdError;
				s.Mde = 2.8 * s.StdError;
				s.CiLow = s.MeanGoalDiff - tUsed * s.StdError;
				s.CiHigh = s.MeanGoalDiff + tUsed * s.StdError;
				s.Z = s.StdError > 0 ? s.MeanGoalDiff / s.StdError : (s.MeanGoalDiff == 0 ? 0 : Math.Sign(s.MeanGoalDiff) * 99.0);
				// Toutes les paires identiques (écart-type nul) : rien à départager sur la variance ;
				// on ne déclare un écart que s'il n'est pas nul.
				s.Significant = s.StdError > 0 ? (s.CiLow > 0 || s.CiHigh < 0) : s.MeanGoalDiff != 0 && n >= 3;
				if (Math.Abs(s.MeanGoalDiff) > 1e-9 && s.PairSd > 0)
					s.PairsNeeded = (int)Math.Ceiling(Math.Pow(2.8 * s.PairSd / Math.Abs(s.MeanGoalDiff), 2));
			}
			else
			{
				s.HalfWidth95 = double.PositiveInfinity;
				s.Mde = double.PositiveInfinity;
				s.CiLow = double.NegativeInfinity;
				s.CiHigh = double.PositiveInfinity;
			}

			string level = s.Confidence.ToString("P0", CultureInfo.InvariantCulture);
			if (s.Significant && s.MeanGoalDiff > 0) { s.VerdictCode = "BETTER"; s.Verdict = $"CANDIDAT MEILLEUR (significatif à {level})"; }
			else if (s.Significant && s.MeanGoalDiff < 0) { s.VerdictCode = "WORSE"; s.Verdict = $"RÉGRESSION : le candidat est moins bon (significatif à {level})"; }
			else if (s.HalfWidth95 <= o.Precision) { s.VerdictCode = "EQUIVALENT"; s.Verdict = $"ÉQUIVALENTS : écart éventuel inférieur à ±{o.Precision.ToString("0.00", CultureInfo.InvariantCulture)} but/match"; }
			else { s.VerdictCode = "INCONCLUSIVE"; s.Verdict = "NON CONCLUANT : variance encore trop grande pour trancher"; }

			if (o.Accept == "noninferior")
			{
				bool ok = s.VerdictCode != "WORSE" && s.CiLow > -o.Margin;
				s.Decision = ok ? "PROMOTE" : "REJECT";
				s.DecisionReason = ok
					? $"non-infériorité : borne basse {s.CiLow.ToString("+0.00;-0.00", CultureInfo.InvariantCulture)} > −{o.Margin.ToString("0.00", CultureInfo.InvariantCulture)}"
					: $"non-infériorité non démontrée (borne basse {s.CiLow.ToString("+0.00;-0.00", CultureInfo.InvariantCulture)}, marge −{o.Margin.ToString("0.00", CultureInfo.InvariantCulture)})";
			}
			else
			{
				s.Decision = s.VerdictCode == "BETTER" ? "PROMOTE" : "REJECT";
				s.DecisionReason = s.VerdictCode == "BETTER"
					? "meilleur de façon significative"
					: "amélioration non démontrée : le champion reste";
			}
			return s;
		}

		public string Format(string oldLabel, string newLabel, SideStats oldStats, SideStats newStats,
			double wallSeconds, double simSeconds, long recomputes, string backend)
		{
			var c = CultureInfo.InvariantCulture;
			var sb = new StringBuilder();
			sb.AppendLine();
			sb.AppendLine("================ DUEL ================");
			sb.AppendLine($"champion : {oldLabel}");
			sb.AppendLine($"candidat : {newLabel}");
			sb.AppendLine($"matchs   : {Matches} en {Waves} vague(s), {Pairs} paires côtés inversés, backend {backend}");
			sb.AppendLine($"arrêt    : {StopReason}");
			sb.AppendLine();
			sb.AppendLine($"candidat  V {WinsNew} / N {Draws} / D {WinsOld}   score {ScoreRate.ToString("P1", c)}   Elo {Elo.ToString("+0;-0;0", c)}");
			sb.AppendLine($"buts      candidat {GoalsNew} – champion {GoalsOld}");
			sb.AppendLine(string.Format(c, "écart     {0:+0.00;-0.00;0.00} but/match   IC{1:0} [{2:+0.00;-0.00;0.00} ; {3:+0.00;-0.00;0.00}]",
				MeanGoalDiff, Confidence * 100, CiLow, CiHigh));
			sb.AppendLine(string.Format(c, "variance  écart-type par paire {0:0.00}, IC95 ±{1:0.00} (visé ±{2:0.00}), z = {3:0.00}",
				PairSd, HalfWidth95, Precision, Z));
			sb.AppendLine(string.Format(c, "          écart minimal détectable avec ces matchs : {0:0.00} but/match", Mde));
			sb.AppendLine();
			sb.AppendLine($"VERDICT   {Verdict}");
			sb.AppendLine($"DÉCISION  {Decision} — {DecisionReason}");
			if (VerdictCode == "INCONCLUSIVE" && PairsNeeded.HasValue)
				sb.AppendLine($"          pour trancher sur cet écart : ~{PairsNeeded} paires (~{2 * PairsNeeded} matchs)");
			sb.AppendLine();
			sb.AppendLine("coût des bots (par appel de GetOutput) :");
			sb.AppendLine(string.Format(c, "  champion  moy {0:0.000} ms  max {1:0.0} ms  erreurs {2}", oldStats.MeanCallMs, oldStats.MaxCallMs, oldStats.Errors));
			sb.AppendLine(string.Format(c, "  candidat  moy {0:0.000} ms  max {1:0.0} ms  erreurs {2}", newStats.MeanCallMs, newStats.MaxCallMs, newStats.Errors));
			if (oldStats.FirstError != null) sb.AppendLine("  1re erreur champion : " + FirstLine(oldStats.FirstError));
			if (newStats.FirstError != null) sb.AppendLine("  1re erreur candidat : " + FirstLine(newStats.FirstError));
			sb.AppendLine(string.Format(c, "simulé {0:0} s de jeu en {1:0} s ({2:0.0}x temps réel cumulé), {3} recalculs de prédiction",
				simSeconds, wallSeconds, wallSeconds > 0 ? simSeconds / wallSeconds : 0, recomputes));
			sb.AppendLine("======================================");
			return sb.ToString();
		}

		private static string FirstLine(string s) => s.Split('\n')[0].Trim();

		private static double EloOf(double score)
		{
			score = Math.Clamp(score, 0.005, 0.995);
			return -400 * Math.Log10(1 / score - 1);
		}

		private static double Sd(double[] x)
		{
			double m = x.Average();
			return Math.Sqrt(x.Sum(v => (v - m) * (v - m)) / (x.Length - 1));
		}

		private static readonly double[] T975 = { double.PositiveInfinity, 12.706, 4.303, 3.182, 2.776, 2.571, 2.447, 2.365, 2.306, 2.262, 2.228 };
		private static readonly double[] T995 = { double.PositiveInfinity, 63.657, 9.925, 5.841, 4.604, 4.032, 3.707, 3.499, 3.355, 3.250, 3.169 };

		/// <summary>Quantile de Student : table exacte jusqu'à 10 ddl, Cornish-Fisher au-delà.</summary>
		private static double TQuantile(int df, double p)
		{
			double[] table = p >= 0.99 ? T995 : T975;
			if (df < table.Length) return table[Math.Max(df, 0)];
			double z = p >= 0.99 ? 2.575829 : 1.959964;
			double z3 = z * z * z, z5 = z3 * z * z, d = df;
			return z + (z3 + z) / (4 * d) + (5 * z5 + 16 * z3 + 3 * z) / (96 * d * d);
		}
	}
}
