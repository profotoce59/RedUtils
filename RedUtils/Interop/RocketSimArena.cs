using System;
using RedUtils.Math;

namespace RedUtils.Interop
{
	/// <summary>
	/// Enveloppe gérée autour d'une arène RocketGPU (API compatible RocketSim, build CPU) : une
	/// voiture, une balle, et de quoi rejouer un scénario court autant de fois qu'on veut.
	///
	/// <para><b>Réutilisée, jamais clonée.</b> La façade expose <c>ArenaClone</c>, mais cloner
	/// reconstruit tout le monde Bullet à chaque candidat — coûteux et inutile ici : poser
	/// l'état de la voiture et de la balle suffit à repartir d'une situation propre. Le compteur
	/// de ticks et les pads de boost ne sont pas remis à zéro, ce qui est sans effet sur une
	/// simulation d'une demi-seconde.</para>
	///
	/// <para><b>Un seul thread à la fois.</b> Une instance n'est pas protégée : c'est le
	/// propriétaire (la recherche, sur son thread de fond) qui garantit l'exclusivité.</para>
	/// </summary>
	public sealed class RocketSimArena : IDisposable
	{
		private IntPtr _arena;
		private readonly uint _carId;

		/// <summary>Vrai si l'arène est utilisable.</summary>
		public bool Valid => _arena != IntPtr.Zero && _carId != 0;

		/// <summary>
		/// Crée l'arène. Initialise RocketGPU au passage si ce n'est pas déjà fait, avec les meshes
		/// trouvés par <see cref="ResolveMeshDir"/>.
		/// </summary>
		/// <param name="team">Équipe de la voiture simulée. Sans effet sur la physique, mais
		/// garde les repères cohérents avec le jeu.</param>
		public RocketSimArena(int team)
		{
			// La bibliothèque native est OPTIONNELLE : sans elle, le premier P/Invoke lève une
			// DllNotFoundException. Non rattrapée, elle remonterait jusqu'au tick du bot et le
			// tuerait — alors que l'absence de RocketGPUC doit seulement rendre Valid faux.
			try
			{
				if (RocketSimNative.IsInitialized() == 0)
				{
					string meshes = ResolveMeshDir();
					if (meshes == null)
					{
						Console.WriteLine("[RocketGPU] meshes de collision introuvables (soccar/*.cmf) : " +
							"définir ROCKETGPU_COLLISION_MESH_DIR, ou lancer native/build-native.ps1 puis rebuilder.");
						return;
					}
					if (RocketSimNative.Init(meshes) != 0)
						return;
				}

				_arena = RocketSimNative.ArenaCreate(120f);
				if (_arena == IntPtr.Zero)
					return;

				_carId = RocketSimNative.ArenaAddCar(_arena, team);
			}
			catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
			{
				// DLL absente, périmée (point d'entrée manquant) ou compilée pour la mauvaise
				// architecture. Dans les trois cas : pas de simulation, et le bot continue.
				Console.WriteLine($"[RocketGPU] bibliothèque native indisponible : {e.Message}");
				_arena = IntPtr.Zero;
				_carId = 0;
			}
		}

		/// <summary>
		/// Dossier des meshes de collision (celui qui contient <c>soccar/</c>), ou null.
		///
		/// <para>Ordre : la variable <c>ROCKETGPU_COLLISION_MESH_DIR</c> (posée par le banc de duel),
		/// puis <c>collision_meshes/</c> à côté de l'exécutable (recopié par <c>Bot.csproj</c>), puis
		/// <c>native/collision_meshes</c> en remontant depuis l'exécutable (exécution depuis le dépôt
		/// sans recopie).</para>
		/// </summary>
		public static string ResolveMeshDir()
		{
			static bool Ok(string dir) => !string.IsNullOrWhiteSpace(dir)
				&& System.IO.Directory.Exists(System.IO.Path.Combine(dir, "soccar"));

			string env = Environment.GetEnvironmentVariable("ROCKETGPU_COLLISION_MESH_DIR");
			if (Ok(env)) return env;

			string local = System.IO.Path.Combine(AppContext.BaseDirectory, "collision_meshes");
			if (Ok(local)) return local;

			var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
			for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
			{
				string candidate = System.IO.Path.Combine(dir.FullName, "native", "collision_meshes");
				if (Ok(candidate)) return candidate;
			}
			return null;
		}

		/// <summary>Pose l'état de la voiture et de la balle : le point de départ d'un candidat.</summary>
		public void Seed(in RocketSimNative.RSCarState car, in RocketSimNative.RSBallState ball)
		{
			RocketSimNative.CarSetState(_arena, _carId, in car);
			RocketSimNative.BallSetState(_arena, in ball);
		}

		/// <summary>Applique des inputs et avance d'un tick.</summary>
		public void Step(in RocketSimNative.RSCarControls controls)
		{
			RocketSimNative.CarSetControls(_arena, _carId, in controls);
			RocketSimNative.ArenaStep(_arena, 1);
		}

		public RocketSimNative.RSCarState GetCar()
		{
			RocketSimNative.CarGetState(_arena, _carId, out var s);
			return s;
		}

		public RocketSimNative.RSBallState GetBall()
		{
			RocketSimNative.BallGetState(_arena, out var s);
			return s;
		}

		public void Dispose()
		{
			if (_arena != IntPtr.Zero)
			{
				RocketSimNative.ArenaDestroy(_arena);
				_arena = IntPtr.Zero;
			}
			GC.SuppressFinalize(this);
		}

		~RocketSimArena() => Dispose();

		// ---------------------------------------------------------------- conversions

		public static RocketSimNative.RSVec3 ToRS(Vec3 v) => new RocketSimNative.RSVec3(v.x, v.y, v.z);
		public static Vec3 ToRU(RocketSimNative.RSVec3 v) => new Vec3(v.X, v.Y, v.Z);

		/// <summary>
		/// Convertit une voiture du jeu en état de simulation.
		///
		/// <para><b>À n'utiliser QUE si <see cref="CanSeedExactly"/> est vrai.</b> Le paquet RLBot
		/// ne contient pas <c>jumpTime</c>, <c>flipTime</c>, <c>isJumping</c>, <c>isFlipping</c>
		/// ni <c>airTimeSinceJump</c> — or ce sont eux qui décident du déclenchement d'un flip.
		/// Ils sont laissés à zéro ici, ce qui n'est exact que pour une voiture au sol dont le saut
		/// et le flip sont encore disponibles. Dans tout autre cas, la simulation décrirait une
		/// voiture différente de la vraie et personne ne le signalerait. Voir AUDIT §7.2.</para>
		/// </summary>
		public static RocketSimNative.RSCarState FromCar(Car car)
		{
			return new RocketSimNative.RSCarState
			{
				Pos = ToRS(car.Location),
				Vel = ToRS(car.Velocity),
				AngVel = ToRS(car.AngularVelocity),
				Forward = ToRS(car.Forward),
				Right = ToRS(car.Right),
				Up = ToRS(car.Up),

				IsOnGround = car.IsGrounded ? 1 : 0,
				HasJumped = car.HasJumped ? 1 : 0,
				HasDoubleJumped = car.HasDoubleJumped ? 1 : 0,
				HasFlipped = 0,
				IsJumping = 0,
				IsFlipping = 0,
				JumpTime = 0f,
				FlipTime = 0f,
				AirTimeSinceJump = 0f,
				FlipRelTorque = new RocketSimNative.RSVec3(0f, 0f, 0f),

				Boost = car.Boost,
				IsBoosting = 0,
				BoostingTime = 0f,
				TimeSinceBoosted = 1f,
				SupersonicTime = 0f,

				HandbrakeVal = 0f,
				IsDemoed = car.IsDemolished ? 1 : 0,
				DemoRespawnTimer = 0f,
			};
		}

		/// <summary>
		/// Vrai si l'état de cette voiture est <b>intégralement</b> reconstructible depuis le
		/// paquet RLBot — c'est-à-dire au sol, saut et flip encore disponibles. Tous les compteurs
		/// manquants valent alors zéro, ce qui est leur vraie valeur.
		///
		/// <para>C'est la précondition de toute simulation fidèle tant qu'un suivi tick par tick
		/// de ces compteurs n'existe pas (AUDIT §7.2).</para>
		/// </summary>
		public static bool CanSeedExactly(Car car)
			=> car.IsGrounded && !car.HasJumped && !car.HasDoubleJumped && !car.IsDemolished;

		/// <summary>
		/// Vrai si la voiture <b>vient de décoller</b> sur son premier saut : en l'air, saut simple
		/// consommé, second saut et flip encore disponibles.
		///
		/// <para>C'est la seule autre situation où l'état de départ est intégralement connu sans
		/// suivi tick par tick, et elle ne l'est qu'à <b>l'instant précis du décollage</b>. Les
		/// compteurs manquants du paquet RLBot (<c>jumpTime</c>, <c>airTimeSinceJump</c>) valent
		/// alors zéro parce que le saut vient de commencer — pas parce qu'on les ignore. Un tick
		/// plus tard ils ont dérivé et l'amorçage redevient faux.</para>
		///
		/// <para>À utiliser avec <see cref="FromCarAtTakeoff"/>, et uniquement sur le front
		/// « au sol → en l'air ». Voir AUDIT §7.2.</para>
		/// </summary>
		public static bool CanSeedAtTakeoff(Car car)
			=> !car.IsGrounded && car.HasJumped && !car.HasDoubleJumped && !car.IsDemolished;

		/// <summary>
		/// État de simulation d'une voiture qui vient de quitter le sol sur son premier saut.
		///
		/// <para><paramref name="airTime"/> est le temps écoulé depuis le décollage. Il doit rester
		/// de l'ordre du tick : c'est ce qui rend l'amorçage exact. Au-delà de la durée maximale de
		/// saut, la poussée est terminée et <c>IsJumping</c> retombe à zéro — le maintenir vrai
		/// ferait décoller une voiture plus haut que la vraie.</para>
		/// </summary>
		public static RocketSimNative.RSCarState FromCarAtTakeoff(Car car, float airTime)
		{
			RocketSimNative.RSCarState state = FromCar(car);

			state.IsOnGround = 0;
			state.HasJumped = 1;
			state.HasDoubleJumped = 0;
			state.HasFlipped = 0;

			// Le saut est encore « en cours » tant que le bouton peut prolonger la poussée : c'est
			// cette fenêtre que les candidats exploitent en maintenant Jump plus ou moins longtemps.
			state.IsJumping = airTime < Car.JumpMaxDuration ? 1 : 0;
			state.JumpTime = airTime;
			state.AirTimeSinceJump = airTime;

			return state;
		}

		public static RocketSimNative.RSBallState BallNow()
		{
			return new RocketSimNative.RSBallState
			{
				Pos = ToRS(Ball.Location),
				Vel = ToRS(Ball.Velocity),
				AngVel = ToRS(Ball.AngularVelocity),
			};
		}
	}
}
