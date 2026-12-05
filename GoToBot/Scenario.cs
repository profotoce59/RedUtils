using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using RedUtils.Math;

// Partagé par GoToBot (en jeu) et ChainDashBench (hors jeu, fichier lié) : les deux bancs lisent
// les scénarios et mesurent l'arrivée exactement de la même façon.

namespace ChainDash
{
	/// <summary>Un cas de test extrait d'un replay (ChainDash/scenarios.json, extract_scenarios.py).</summary>
	internal sealed class Scenario
	{
		public string Id;
		public string Category;
		public Vec3 StartLocation, StartVelocity, StartRotation, StartAngularVelocity;
		public float StartBoost;
		public Vec3 Target;

		public float RefTime, RefSpeedAtTarget, RefBoostUsed;
		/// <summary>Instant où Titan atteint 2200 uu/s (supersonique), depuis le départ ; NaN si absent
		/// (scenarios.json n'a ce champ que dans sa version longue, extend_scenarios.py).</summary>
		public float RefTimeToSupersonic = float.NaN;
		public int RefDashes;
		public float IdealNoBoost, IdealBoost;
		public float Distance, V0, AngleToTarget;
		/// <summary>Faux pour les départs générés (synth, lance) : pas de temps de Titan, la référence
		/// est l'idéal en ligne droite avec boost.</summary>
		public bool HasTitan => Category != "synth" && Category != "lance";
		/// <summary>Trajectoire de Titan (affichage en jeu).</summary>
		public List<Vec3> Path = new List<Vec3>();

		/// <summary>Direction sol départ → cible, et longueur. La cible est franchie quand la
		/// projection de la voiture sur cette direction dépasse la longueur.</summary>
		public Vec3 Direction;
		public float Length;

		public static List<Scenario> Load(string path)
		{
			var list = new List<Scenario>();
			using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
			foreach (JsonElement e in doc.RootElement.GetProperty("scenarios").EnumerateArray())
			{
				JsonElement start = e.GetProperty("start");
				JsonElement reference = e.GetProperty("reference");
				JsonElement ideal = e.GetProperty("ideal_straight");
				JsonElement summary = e.GetProperty("summary");
				var sc = new Scenario
				{
					Id = e.GetProperty("id").GetString(),
					Category = e.TryGetProperty("category", out JsonElement cat) ? cat.GetString() : "?",
					StartLocation = V(start.GetProperty("location")),
					StartVelocity = V(start.GetProperty("velocity")),
					StartRotation = V(start.GetProperty("rotation")),
					StartAngularVelocity = V(start.GetProperty("angular_velocity")),
					StartBoost = start.GetProperty("boost").GetSingle(),
					Target = V(e.GetProperty("target")),
					RefTime = reference.GetProperty("time").GetSingle(),
					RefSpeedAtTarget = reference.GetProperty("speed_at_target").GetSingle(),
					RefBoostUsed = reference.GetProperty("boost_used").GetSingle(),
					RefDashes = reference.GetProperty("dashes").GetInt32(),
					IdealNoBoost = ideal.GetProperty("no_boost").GetSingle(),
					IdealBoost = ideal.GetProperty("boost").GetSingle(),
					Distance = summary.GetProperty("distance").GetSingle(),
					V0 = summary.GetProperty("v0").GetSingle(),
					AngleToTarget = summary.GetProperty("angle_to_target_deg").GetSingle(),
				};
				if (reference.TryGetProperty("time_to_supersonic", out JsonElement tss) && tss.ValueKind == JsonValueKind.Number)
					sc.RefTimeToSupersonic = tss.GetSingle();
				foreach (JsonElement p in e.GetProperty("path").EnumerateArray())
					sc.Path.Add(new Vec3(p[1].GetSingle(), p[2].GetSingle(), p[3].GetSingle()));

				sc.ComputeChord();
				list.Add(sc);
			}
			return list;
		}

		/// <summary>Calcule <see cref="Direction"/> et <see cref="Length"/> depuis le départ et la cible.</summary>
		public void ComputeChord()
		{
			Vec3 chord = (Target - StartLocation).Flatten();
			Length = chord.Length();
			Direction = chord.Normalize();
		}

		private static Vec3 V(JsonElement a) => new Vec3(a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle());

		/// <summary>Écart latéral (uu, signé) d'un point par rapport à la droite départ → cible.
		/// Même convention que extract_scenarios.py.</summary>
		public float Lateral(Vec3 point)
		{
			Vec3 rel = (point - StartLocation).Flatten();
			return rel.x * Direction.y - rel.y * Direction.x;
		}

		public float Progress(Vec3 point) => (point - StartLocation).Flatten().Dot(Direction);
	}
}
