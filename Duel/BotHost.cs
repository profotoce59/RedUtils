using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using RLBotDotNet;

namespace Duel
{
	/// <summary>
	/// Contexte de chargement isolé pour UNE version de bot dans UN match.
	///
	/// <para><b>Pourquoi un contexte par match et par version.</b> RedUtils garde l'état du jeu dans
	/// des <c>static</c> (<c>Ball</c>, <c>Field</c>, <c>Game</c>, <c>Cars</c>…). Deux matchs simultanés
	/// dans le même contexte se marcheraient dessus, et deux versions ne peuvent de toute façon pas
	/// cohabiter (mêmes noms d'assemblies). Chaque contexte charge sa propre copie de
	/// <c>Bot.dll</c> + <c>RedUtils.dll</c>, donc ses propres statiques — exactement comme un
	/// processus par version dans RLBot, où les coéquipiers d'une même version partagent un
	/// processus.</para>
	///
	/// <para><b>Ce qui est partagé</b> : <c>RLBotDotNet</c> et <c>FlatBuffers</c>, renvoyés au contexte
	/// par défaut. Les types <c>rlbot.flat.*</c> et <c>RLBotDotNet.Bot</c> sont alors les mêmes pour le
	/// banc et pour tous les bots, ce qui permet de leur passer le paquet construit ici, et
	/// l'interception du DllImport de RLBotDotNet (<see cref="CoreStub"/>) vaut pour tous.</para>
	/// </summary>
	public sealed class BotLoadContext : AssemblyLoadContext
	{
		private static readonly HashSet<string> Shared = new(StringComparer.OrdinalIgnoreCase)
		{
			"RLBotDotNet", "FlatBuffers",
		};

		private readonly string _dir;

		public BotLoadContext(string dir, string name) : base(name, isCollectible: true)
		{
			_dir = dir;
		}

		protected override Assembly Load(AssemblyName name)
		{
			if (Shared.Contains(name.Name)) return null;
			string path = Path.Combine(_dir, name.Name + ".dll");
			return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
		}

		/// <summary>Natifs du bot (RocketGPUC.dll, RocketSimC.dll des anciennes versions) : pris dans
		/// SON dossier, pas dans celui du banc.</summary>
		protected override IntPtr LoadUnmanagedDll(string name)
		{
			foreach (string candidate in new[] { name, name + ".dll", "lib" + name + ".so", "lib" + name + ".dylib" })
			{
				string path = Path.Combine(_dir, candidate);
				if (File.Exists(path)) return LoadUnmanagedDllFromPath(path);
			}
			return IntPtr.Zero;
		}
	}

	/// <summary>Une version de bot prête à être instanciée : dossier de build + type du bot.</summary>
	public sealed class BotVersion
	{
		public string Label { get; }
		public string Dir { get; }
		public string TypeName { get; }

		public BotVersion(string label, string dir)
		{
			Label = label;
			Dir = Path.GetFullPath(dir);
			string dll = Path.Combine(Dir, "Bot.dll");
			if (!File.Exists(dll))
				throw new FileNotFoundException($"Bot.dll introuvable dans {Dir} (attendu : la sortie de build du projet Bot).");

			// Repérage du type une fois, dans un contexte jetable.
			var probe = new BotLoadContext(Dir, $"probe:{label}");
			try
			{
				Assembly asm = probe.LoadFromAssemblyPath(dll);
				Type t = FindBotType(asm)
					?? throw new InvalidOperationException($"Aucune classe concrète dérivée de RLBotDotNet.Bot dans {dll}.");
				TypeName = t.FullName;
			}
			finally
			{
				probe.Unload();
			}
		}

		internal static Type FindBotType(Assembly asm)
		{
			Type[] types;
			try { types = asm.GetTypes(); }
			catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
			return types.FirstOrDefault(t => typeof(Bot).IsAssignableFrom(t) && !t.IsAbstract
				&& t.GetConstructor(new[] { typeof(string), typeof(int), typeof(int) }) != null);
		}
	}

	/// <summary>
	/// Les voitures d'UNE version dans UN match : son contexte isolé et ses instances de bot.
	/// </summary>
	public sealed class BotSide : IDisposable
	{
		private static readonly PropertyInfo RendererProp =
			typeof(Bot).GetProperty("Renderer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

		private BotLoadContext _context;
		private readonly Bot[] _bots;
		private readonly RLBotDotNet.Renderer.BotLoopRenderer[] _renderers;

		public BotVersion Version { get; }
		/// <summary>Indices des voitures (dans le paquet) pilotées par cette version.</summary>
		public int[] CarIndices { get; }

		// Mesures, lues par le rapport.
		public long Calls;
		public long Errors;
		public long Ticks;              // Stopwatch ticks passés dans GetOutput
		public double MaxCallMs;
		public string FirstError;

		public BotSide(BotVersion version, int[] carIndices, int team, string baseName, int matchId)
		{
			Version = version;
			CarIndices = carIndices;
			_context = new BotLoadContext(version.Dir, $"match{matchId}:{version.Label}");
			Assembly asm = _context.LoadFromAssemblyPath(Path.Combine(version.Dir, "Bot.dll"));
			Type type = asm.GetType(version.TypeName, throwOnError: true);

			_bots = new Bot[carIndices.Length];
			_renderers = new RLBotDotNet.Renderer.BotLoopRenderer[carIndices.Length];
			for (int k = 0; k < carIndices.Length; k++)
			{
				// Nommage de RLBot pour des doublons : « MyBot », « MyBot (2) »… Le bot s'en sert
				// (Me.Name == "MyBot" active ShotSearch et les traces) : chaque version reçoit le
				// même traitement que si elle jouait seule dans RLBot.
				string name = k == 0 ? baseName : $"{baseName} ({k + 1})";
				Bot bot = (Bot)Activator.CreateInstance(type, name, team, carIndices[k]);
				// BotManager pose ce renderer avant le premier tick ; sans lui, RedUtils plante au
				// premier dessin (ExtendedRenderer(null)).
				// Constructeur non public : on passe par la réflexion, une fois par bot.
				var renderer = (RLBotDotNet.Renderer.BotLoopRenderer)Activator.CreateInstance(
					typeof(RLBotDotNet.Renderer.BotLoopRenderer),
					BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
					new object[] { carIndices[k] }, null);
				RendererProp.GetSetMethod(nonPublic: true).Invoke(bot, new[] { renderer });
				_bots[k] = bot;
				_renderers[k] = renderer;
			}
		}

		/// <summary>
		/// Un tick pour chaque voiture de cette version. Le contexte natif (FieldInfo, prédiction)
		/// doit avoir été posé sur ce thread par l'appelant.
		/// </summary>
		public void Tick(rlbot.flat.GameTickPacket packet, RGBControls[] controls, int controlOffset)
		{
			for (int k = 0; k < _bots.Length; k++)
			{
				// Comme BotManager : un paquet de rendu neuf par tick (sinon il grossit sans fin).
				_renderers[k].StartPacket();

				long t0 = Stopwatch.GetTimestamp();
				Controller c;
				try
				{
					c = _bots[k].GetOutput(packet);
				}
				catch (Exception e)
				{
					// RLBot attrape aussi les exceptions du bot et continue : on fait pareil, mais on
					// les compte — une version qui lève est un résultat en soi.
					Errors++;
					FirstError ??= e.ToString();
					c = default;
				}
				long dt = Stopwatch.GetTimestamp() - t0;
				Ticks += dt;
				Calls++;
				double ms = dt * 1000.0 / Stopwatch.Frequency;
				if (ms > MaxCallMs) MaxCallMs = ms;

				controls[controlOffset + CarIndices[k]] = new RGBControls
				{
					Throttle = c.Throttle, Steer = c.Steer, Pitch = c.Pitch, Yaw = c.Yaw, Roll = c.Roll,
					Jump = c.Jump ? 1 : 0, Boost = c.Boost ? 1 : 0, Handbrake = c.Handbrake ? 1 : 0,
				};
			}
		}

		public void Dispose()
		{
			foreach (Bot b in _bots)
			{
				try { b?.Dispose(); } catch { /* fin de match : on ne laisse pas un Dispose bloquer */ }
			}
			_context?.Unload();
			_context = null;
		}
	}
}
