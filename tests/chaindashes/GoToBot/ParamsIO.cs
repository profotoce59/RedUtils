using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using RedUtils;

// Partagé par GoToBot (en jeu) et ChainDashBench (hors jeu, fichier lié), comme Scenario.cs.
// Tout ce qui ne sert qu'aux tests autour de RedUtils.ChainDashParams : plages de recherche du banc,
// lecture / écriture de params.json, dossier ChainDash/ des tests. L'action RedUtils.ChainDash, elle,
// n'en dépend pas : un bot l'utilise avec les défauts du code ou ses propres ChainDashParams.

namespace ChainDash
{
	/// <summary>Plage de recherche d'un réglage. <c>Integer</c> : valeur arrondie (ticks, booléens 0/1).</summary>
	internal readonly struct ParamRange
	{
		public readonly float Min, Max;
		public readonly bool Integer;
		public ParamRange(float min, float max, bool integer = false)
		{
			Min = min; Max = max; Integer = integer;
		}
	}

	internal static class ParamsIO
	{
		/// <summary>
		/// Plages du banc (search), resserrées autour des valeurs de Titan (skill /chaindash). Un réglage
		/// absent d'ici n'est pas cherché. Un nouveau réglage de ChainDashParams : l'ajouter ici.
		/// </summary>
		public static readonly IReadOnlyDictionary<string, ParamRange> Ranges = new Dictionary<string, ParamRange>
		{
			["EntrySettleVz"] = new ParamRange(0.5f, 20),
			["EntrySettleTicks"] = new ParamRange(1, 30, true),
			["StartMaxAngleDeg"] = new ParamRange(5, 45),
			["StopSpeed"] = new ParamRange(2000, 2400),
			["MinDistance"] = new ParamRange(0, 600),
			["LatencyTicks"] = new ParamRange(0, 3, true),
			["EntryJumpTicks"] = new ParamRange(1, 6, true),
			["EntryDodgeTicks"] = new ParamRange(2, 90, true),
			["EntryFixedDodgeTicks"] = new ParamRange(2, 90, true),
			["EntryFixedDodgeZ"] = new ParamRange(50, 70),
			["EntryDodgeZ"] = new ParamRange(50, 75),
			["EntryUpPitchDeg"] = new ParamRange(-30, -10),
			["EntryUpRollDeg"] = new ParamRange(10, 35),
			["EntryBoostVz"] = new ParamRange(-100, 250),
			["EntryPushSpeed"] = new ParamRange(500, 2300),
			["EntryMaxSpeed"] = new ParamRange(2000, 2400),
			["EntryPitchDeg"] = new ParamRange(-20, 0),
			["EntryRollDeg"] = new ParamRange(25, 40),
			["EntryAttSpanDeg"] = new ParamRange(2, 20),
			["EntryAttKd"] = new ParamRange(0, 0.3f),
			["EntryTrack"] = new ParamRange(0, 1, true),
			["EntryTrackMaxSpeed"] = new ParamRange(0, 2300),
			["EntryTrackSpanDeg"] = new ParamRange(1, 15),
			["EntryTrackKd"] = new ParamRange(0, 0.3f),
			["EntryCancel"] = new ParamRange(0.6f, 1),
			["ReDashDelayTicks"] = new ParamRange(0, 8, true),
			["DodgeAngleDeg"] = new ParamRange(30, 60),
			["DodgeAngleFastDeg"] = new ParamRange(45, 90),
			["FastSpeed"] = new ParamRange(1200, 2200),
			["DodgeAngleSupersonicDeg"] = new ParamRange(65, 100),
			["SupersonicDashSpeed"] = new ParamRange(2000, 2300),
			["SideTiltDeg"] = new ParamRange(3, 20),
			["SideRateDps"] = new ParamRange(20, 200),
			["DodgeAngleFlatDeg"] = new ParamRange(45, 90),
			["FlatAngleTiltDeg"] = new ParamRange(0, 15),
			["FlatAngleMaxRateDps"] = new ParamRange(0, 10000),
			["FlatDiagonal"] = new ParamRange(0, 1, true),
			["FlatDashMinRollDeg"] = new ParamRange(-2, 6),
			["FlatDashMinNoseDeg"] = new ParamRange(-16, -8),
			["FlatWaitTicks"] = new ParamRange(2, 20, true),
			["FlatCounterRoll"] = new ParamRange(0, 1, true),
			["SteerWithDashTicks"] = new ParamRange(0, 12, true),
			["AltMaxErrDeg"] = new ParamRange(5, 45),
			["ChainCancelTicks"] = new ParamRange(0, 8, true),
			["DashPitchDeg"] = new ParamRange(-16, -4),
			["ChainPitchSpanDeg"] = new ParamRange(0.5f, 10),
			["HandbrakeTicks"] = new ParamRange(0, 8, true),
			["HandbrakeOnGround"] = new ParamRange(0, 1, true),
			["GroundReDashTicks"] = new ParamRange(1, 40, true),
			["CruiseSpeed"] = new ParamRange(2000, 2300),
			["CruiseReEntrySpeed"] = new ParamRange(1800, 2200),
			["LandHandbrakeTicks"] = new ParamRange(0, 30, true),
			["WaveGain"] = new ParamRange(0, 600),
			["WaveBoostGain"] = new ParamRange(0, 600),
			["WaveNoseDeg"] = new ParamRange(-5, 15),
			["WaveDodgeZ"] = new ParamRange(25, 45),
			["WaveMinNoseDeg"] = new ParamRange(-15, 0),
			["WaveMaxAngleDeg"] = new ParamRange(1, 15),
			["WaveTime"] = new ParamRange(0.5f, 1.5f),
			["ChainThrottle"] = new ParamRange(0, 1),
			["ChainBoost"] = new ParamRange(0, 1, true),
			["UseBoost"] = new ParamRange(0, 1, true),
			["BoostMaxAngleDeg"] = new ParamRange(5, 45),
			["SteerGain"] = new ParamRange(1, 8),
		};

		/// <summary>Les réglages cherchables, dans l'ordre de déclaration de ChainDashParams.</summary>
		public static IReadOnlyList<(FieldInfo Field, ParamRange Range)> Searchable { get; } =
			typeof(ChainDashParams).GetFields(BindingFlags.Public | BindingFlags.Instance)
				.Where(f => f.FieldType == typeof(float) && Ranges.ContainsKey(f.Name))
				.Select(f => (f, Ranges[f.Name]))
				.ToList();

		private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
		{
			IncludeFields = true,
			WriteIndented = true,
		};

		public static string ToJson(this ChainDashParams p) => JsonSerializer.Serialize(p, JsonOpts);

		public static ChainDashParams FromJson(string json) =>
			JsonSerializer.Deserialize<ChainDashParams>(json, JsonOpts) ?? new ChainDashParams();

		/// <summary>Lit un fichier ; null s'il n'existe pas. Les réglages absents gardent le défaut du code.</summary>
		public static ChainDashParams Load(string path) =>
			File.Exists(path) ? FromJson(File.ReadAllText(path)) : null;

		public static void Save(this ChainDashParams p, string path)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
			File.WriteAllText(path, p.ToJson());
		}

		/// <summary>
		/// Dossier <c>ChainDash/</c> des tests (<c>tests/chaindashes/ChainDash</c>), cherché en remontant
		/// depuis l'exécutable puis depuis le dossier courant (la racine du dépôt convient). Null si
		/// introuvable.
		/// </summary>
		public static string FindChainDashDir()
		{
			foreach (string root in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
			{
				DirectoryInfo d = new DirectoryInfo(root);
				for (int i = 0; i < 8 && d != null; i++, d = d.Parent)
				{
					foreach (string candidate in new[]
					{
						Path.Combine(d.FullName, "ChainDash"),
						Path.Combine(d.FullName, "tests", "chaindashes", "ChainDash"),
					})
					{
						if (File.Exists(Path.Combine(candidate, "scenarios.json")))
							return candidate;
					}
				}
			}
			return null;
		}

		/// <summary>Réglages en usage pour les tests : <c>ChainDash/params.json</c> s'il existe, sinon
		/// les défauts du code.</summary>
		public static ChainDashParams LoadDefault()
		{
			string dir = FindChainDashDir();
			return (dir != null ? Load(Path.Combine(dir, "params.json")) : null) ?? new ChainDashParams();
		}

		/// <summary>Une ligne « Nom=valeur » par réglage cherchable.</summary>
		public static string Describe(this ChainDashParams p)
		{
			var sb = new StringBuilder();
			foreach (var (f, r) in Searchable)
			{
				float v = (float)f.GetValue(p);
				sb.Append(f.Name).Append('=')
					.Append(v.ToString(r.Integer ? "0" : "0.###", CultureInfo.InvariantCulture)).Append(' ');
			}
			return sb.ToString().TrimEnd();
		}
	}
}
