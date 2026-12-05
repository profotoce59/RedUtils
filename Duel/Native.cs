using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Duel
{
	// ------------------------------------------------------------------ structures (rocketgpu_batch.h)

	[StructLayout(LayoutKind.Sequential)]
	public struct RGBVec3
	{
		public float X, Y, Z;
		public RGBVec3(float x, float y, float z) { X = x; Y = y; Z = z; }
	}

	/// <summary>Miroir exact de <c>RGBCar</c> (rocketgpu_batch.h) : 136 octets, uint64 aligné sur 8.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct RGBCar
	{
		public RGBVec3 Pos, Vel, AngVel;
		public RGBVec3 Forward, Right, Up;
		public float Boost;
		public int IsOnGround, HasJumped, HasDoubleJumped, IsSupersonic, IsDemoed, DrivingDisabled;
		public ulong LatestTouchTick;
		public RGBVec3 TouchLocation, TouchNormal;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct RGBBall
	{
		public RGBVec3 Pos, Vel, AngVel;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct RGBEnv
	{
		public uint Tick, BlueScore, OrangeScore;
		public int LastScoredTeam, GoalScoredThisTick;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct RGBPad
	{
		public int IsActive;
		public float Cooldown;
		public int IsBig;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct RGBControls
	{
		public float Throttle, Steer, Pitch, Yaw, Roll;
		public int Jump, Boost, Handbrake;
	}

	/// <summary>
	/// RocketGPUBatch.dll chargée explicitement depuis un chemin (cuda/ ou cpu/) : les deux builds
	/// exportent les mêmes symboles, le choix se fait à l'exécution (--backend).
	/// </summary>
	public sealed unsafe class BatchSim : IDisposable
	{
		private readonly IntPtr _lib;
		private IntPtr _sim;

		private readonly delegate* unmanaged[Cdecl]<int> _backend;
		private readonly delegate* unmanaged[Cdecl]<byte*, int> _setMeshDir;
		private readonly delegate* unmanaged[Cdecl]<IntPtr> _lastError;
		private readonly delegate* unmanaged[Cdecl]<int, int, int*, ulong, IntPtr> _create;
		private readonly delegate* unmanaged[Cdecl]<IntPtr, void> _destroy;
		private readonly delegate* unmanaged[Cdecl]<IntPtr, int> _padsPerEnv;
		private readonly delegate* unmanaged[Cdecl]<IntPtr, RGBVec3*, int*, int, int> _padLayout;
		private readonly delegate* unmanaged[Cdecl]<IntPtr, int*, int, int, int, ulong*, int> _resetKickoff;
		private readonly delegate* unmanaged[Cdecl]<IntPtr, RGBControls*, int, int> _setControls;
		private readonly delegate* unmanaged[Cdecl]<IntPtr, int, int> _step;
		private readonly delegate* unmanaged[Cdecl]<IntPtr, RGBCar*, RGBBall*, RGBEnv*, RGBPad*, int> _getState;

		public int EnvCount { get; }
		public int CarsPerEnv { get; }
		public int PadsPerEnv { get; }
		public bool IsCuda { get; }

		public BatchSim(string libPath, string meshDir, int envCount, int carsPerEnv, int[] teams, ulong seed)
		{
			_lib = NativeLibrary.Load(libPath);
			_backend = (delegate* unmanaged[Cdecl]<int>)Export("rgb_backend");
			_setMeshDir = (delegate* unmanaged[Cdecl]<byte*, int>)Export("rgb_set_mesh_dir");
			_lastError = (delegate* unmanaged[Cdecl]<IntPtr>)Export("rgb_last_error");
			_create = (delegate* unmanaged[Cdecl]<int, int, int*, ulong, IntPtr>)Export("rgb_create");
			_destroy = (delegate* unmanaged[Cdecl]<IntPtr, void>)Export("rgb_destroy");
			_padsPerEnv = (delegate* unmanaged[Cdecl]<IntPtr, int>)Export("rgb_pads_per_env");
			_padLayout = (delegate* unmanaged[Cdecl]<IntPtr, RGBVec3*, int*, int, int>)Export("rgb_pad_layout");
			_resetKickoff = (delegate* unmanaged[Cdecl]<IntPtr, int*, int, int, int, ulong*, int>)Export("rgb_reset_kickoff");
			_setControls = (delegate* unmanaged[Cdecl]<IntPtr, RGBControls*, int, int>)Export("rgb_set_controls");
			_step = (delegate* unmanaged[Cdecl]<IntPtr, int, int>)Export("rgb_step");
			_getState = (delegate* unmanaged[Cdecl]<IntPtr, RGBCar*, RGBBall*, RGBEnv*, RGBPad*, int>)Export("rgb_get_state");

			IsCuda = _backend() == 1;

			// Chemin passé en ANSI (page de code système) : c'est ce que std::filesystem::path(const
			// char*) attend sous MSVC. Encoding.Default serait de l'UTF-8 en .NET 5+.
			IntPtr mesh = Marshal.StringToHGlobalAnsi(meshDir);
			try { Check(_setMeshDir((byte*)mesh), "rgb_set_mesh_dir"); }
			finally { Marshal.FreeHGlobal(mesh); }

			fixed (int* t = teams)
				_sim = _create(envCount, carsPerEnv, t, seed);
			if (_sim == IntPtr.Zero)
				throw new InvalidOperationException("rgb_create : " + LastError());

			EnvCount = envCount;
			CarsPerEnv = carsPerEnv;
			PadsPerEnv = _padsPerEnv(_sim);
		}

		private IntPtr Export(string name) => NativeLibrary.GetExport(_lib, name);

		private string LastError() => Marshal.PtrToStringAnsi(_lastError()) ?? "";

		private void Check(int code, string what)
		{
			if (code != 0) throw new InvalidOperationException($"{what} : {LastError()}");
		}

		public int PadLayout(RGBVec3[] pos, int[] isBig)
		{
			fixed (RGBVec3* p = pos)
			fixed (int* b = isBig)
				return _padLayout(_sim, p, b, pos.Length);
		}

		public void ResetKickoff(int[] mask, int countdownTicks, bool keepPads, bool resetScore, ulong[] seeds)
		{
			fixed (int* m = mask)
			fixed (ulong* s = seeds)
				Check(_resetKickoff(_sim, m, countdownTicks, keepPads ? 1 : 0, resetScore ? 1 : 0, s), "rgb_reset_kickoff");
		}

		public void SetControls(RGBControls[] controls)
		{
			fixed (RGBControls* c = controls)
				Check(_setControls(_sim, c, controls.Length), "rgb_set_controls");
		}

		public void Step(int ticks) => Check(_step(_sim, ticks), "rgb_step");

		public void GetState(RGBCar[] cars, RGBBall[] balls, RGBEnv[] envs, RGBPad[] pads)
		{
			fixed (RGBCar* c = cars)
			fixed (RGBBall* b = balls)
			fixed (RGBEnv* e = envs)
			fixed (RGBPad* p = pads)
				Check(_getState(_sim, c, b, e, p), "rgb_get_state");
		}

		public void Dispose()
		{
			if (_sim != IntPtr.Zero)
			{
				_destroy(_sim);
				_sim = IntPtr.Zero;
			}
		}
	}

	/// <summary>
	/// Remplaçant de <c>RLBot_Core_Interface.dll</c> (native/RocketGPUBatch/rlbot_core_stub.cpp).
	///
	/// <para>RLBotDotNet appelle <c>[DllImport("dll/RLBot_Core_Interface.dll")]</c>. On intercepte
	/// cette résolution pour TOUTE l'assembly RLBotDotNet — partagée par tous les bots, qui la
	/// chargent depuis le contexte par défaut (voir <see cref="BotLoadContext"/>).</para>
	/// </summary>
	public static unsafe class CoreStub
	{
		private static IntPtr _lib;
		private static delegate* unmanaged[Cdecl]<byte*, int, byte*, int, void> _setContext;
		private static delegate* unmanaged[Cdecl]<void> _clearContext;

		public static void Install(string stubPath)
		{
			_lib = NativeLibrary.Load(stubPath);
			_setContext = (delegate* unmanaged[Cdecl]<byte*, int, byte*, int, void>)NativeLibrary.GetExport(_lib, "rlbot_stub_set_context");
			_clearContext = (delegate* unmanaged[Cdecl]<void>)NativeLibrary.GetExport(_lib, "rlbot_stub_clear_context");

			Assembly rlbot = typeof(RLBotDotNet.Bot).Assembly;
			NativeLibrary.SetDllImportResolver(rlbot, (name, asm, path) =>
				name.Contains("RLBot_Core_Interface", StringComparison.OrdinalIgnoreCase) ? _lib : IntPtr.Zero);
		}

		/// <summary>Contexte du thread courant. Les pointeurs doivent rester épinglés jusqu'à
		/// <see cref="Clear"/>.</summary>
		public static void Set(byte* field, int fieldLen, byte* pred, int predLen) => _setContext(field, fieldLen, pred, predLen);

		public static void Clear() => _clearContext();
	}

	/// <summary>
	/// Prédiction de balle du banc : RocketGPU CPU via RocketGPUC.dll (la même façade que le bot,
	/// API rsc_*), une arène sans voiture par match. Exécutée sur le thread du match.
	/// </summary>
	public static class PredictionNative
	{
		private const string Lib = "RocketGPUC";

		[StructLayout(LayoutKind.Sequential)]
		public struct RSBallState
		{
			public RGBVec3 Pos, Vel, AngVel;
		}

		[DllImport(Lib, EntryPoint = "rsc_init", CharSet = CharSet.Ansi)]
		public static extern int Init(string collisionMeshesFolder);

		[DllImport(Lib, EntryPoint = "rsc_arena_create")]
		public static extern IntPtr ArenaCreate(float tickRate);

		[DllImport(Lib, EntryPoint = "rsc_arena_destroy")]
		public static extern void ArenaDestroy(IntPtr arena);

		[DllImport(Lib, EntryPoint = "rsc_arena_step")]
		public static extern void ArenaStep(IntPtr arena, int ticks);

		[DllImport(Lib, EntryPoint = "rsc_ball_set_state")]
		public static extern void BallSetState(IntPtr arena, in RSBallState state);

		[DllImport(Lib, EntryPoint = "rsc_ball_get_state")]
		public static extern void BallGetState(IntPtr arena, out RSBallState state);
	}

	public static class Paths
	{
		/// <summary>Dossier contenant soccar/*.cmf : argument, variable d'environnement, ou
		/// collision_meshes/ à côté de l'exécutable / native/collision_meshes en remontant.</summary>
		public static string ResolveMeshDir(string explicitDir)
		{
			static bool Ok(string d) => !string.IsNullOrWhiteSpace(d) && Directory.Exists(Path.Combine(d, "soccar"));

			if (Ok(explicitDir)) return Path.GetFullPath(explicitDir);
			string env = Environment.GetEnvironmentVariable("ROCKETGPU_COLLISION_MESH_DIR");
			if (Ok(env)) return Path.GetFullPath(env);
			string local = Path.Combine(AppContext.BaseDirectory, "collision_meshes");
			if (Ok(local)) return local;
			var dir = new DirectoryInfo(AppContext.BaseDirectory);
			for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
			{
				string c = Path.Combine(dir.FullName, "native", "collision_meshes");
				if (Ok(c)) return c;
			}
			return null;
		}
	}
}
