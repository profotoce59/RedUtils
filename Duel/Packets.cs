using System;
using FlatBuffers;
using rlbot.flat;

namespace Duel
{
	/// <summary>
	/// Construction des flatbuffers RLBot v4 (schéma de RLBotDotNet 2.0.0) à partir de l'état
	/// RocketGPU. Seuls les champs lus par un bot sont renseignés avec soin ; les autres sont aux
	/// valeurs par défaut du schéma.
	///
	/// <para>Règle FlatBuffers à respecter partout : chaînes, vecteurs et sous-tables AVANT le
	/// Start de la table parente ; structs (Vector3, Rotator) créés en ligne, juste avant leur Add.</para>
	/// </summary>
	public static class Packets
	{
		public const float GravityZ = -650f;

		// Octane, tel que RLBot le rapporte (hitbox publiée, sans la marge Bullet de 2,5 uu).
		private const float HitboxLength = 118.0074f, HitboxWidth = 84.19941f, HitboxHeight = 36.15907f;
		private static readonly RGBVec3 HitboxOffset = new(13.87566f, 0f, 20.75499f);

		/// <summary>Convention RLBot (Unreal) : l'inverse exact de RedUtils <c>Mat3x3(Vec3 rotation)</c>.</summary>
		public static (float pitch, float yaw, float roll) ToEuler(in RGBVec3 f, in RGBVec3 r, in RGBVec3 u)
		{
			float pitch = MathF.Asin(Math.Clamp(f.Z, -1f, 1f));
			float yaw = MathF.Atan2(f.Y, f.X);
			float roll = MathF.Atan2(-r.Z, u.Z);
			return (pitch, yaw, roll);
		}

		private static Offset<Physics> Phys(FlatBufferBuilder b, in RGBVec3 pos, in RGBVec3 vel, in RGBVec3 angVel,
			float pitch, float yaw, float roll)
		{
			Physics.StartPhysics(b);
			Physics.AddLocation(b, Vector3.CreateVector3(b, pos.X, pos.Y, pos.Z));
			Physics.AddRotation(b, Rotator.CreateRotator(b, pitch, yaw, roll));
			Physics.AddVelocity(b, Vector3.CreateVector3(b, vel.X, vel.Y, vel.Z));
			Physics.AddAngularVelocity(b, Vector3.CreateVector3(b, angVel.X, angVel.Y, angVel.Z));
			return Physics.EndPhysics(b);
		}

		// ------------------------------------------------------------------ FieldInfo

		/// <summary>FieldInfo : pads dans l'ordre RLBot, puis les deux buts.</summary>
		public static byte[] BuildFieldInfo(RGBVec3[] padPos, bool[] padBig)
		{
			var b = new FlatBufferBuilder(4096);

			var pads = new Offset<BoostPad>[padPos.Length];
			for (int i = 0; i < padPos.Length; i++)
			{
				BoostPad.StartBoostPad(b);
				BoostPad.AddLocation(b, Vector3.CreateVector3(b, padPos[i].X, padPos[i].Y, padPos[i].Z));
				BoostPad.AddIsFullBoost(b, padBig[i]);
				pads[i] = BoostPad.EndBoostPad(b);
			}
			VectorOffset padVec = FieldInfo.CreateBoostPadsVector(b, pads);

			var goals = new Offset<GoalInfo>[2];
			for (int team = 0; team < 2; team++)
			{
				float side = team == 0 ? -1f : 1f;
				GoalInfo.StartGoalInfo(b);
				GoalInfo.AddTeamNum(b, team);
				GoalInfo.AddLocation(b, Vector3.CreateVector3(b, 0f, 5120f * side, 321.3875f));
				GoalInfo.AddDirection(b, Vector3.CreateVector3(b, 0f, -side, 0f));
				GoalInfo.AddWidth(b, 1785.5f);
				GoalInfo.AddHeight(b, 642.775f);
				goals[team] = GoalInfo.EndGoalInfo(b);
			}
			VectorOffset goalVec = FieldInfo.CreateGoalsVector(b, goals);

			b.Finish(FieldInfo.CreateFieldInfo(b, padVec, goalVec).Value);
			return b.SizedByteArray();
		}

		// ------------------------------------------------------------------ GameTickPacket

		public struct TouchInfo
		{
			public bool Valid;
			public string PlayerName;
			public float GameSeconds;
			public RGBVec3 Location, Normal;
			public int Team, PlayerIndex;
		}

		public struct GameInfoView
		{
			public float SecondsElapsed, TimeRemaining;
			public bool IsOvertime, IsRoundActive, IsKickoffPause, IsMatchEnded;
			public int FrameNum;
			public int BlueScore, OrangeScore;
		}

		/// <summary>
		/// Construit le paquet dans <paramref name="b"/> (vidé au préalable) et renvoie la vue
		/// lisible. Le tampon reste valable jusqu'au prochain appel avec le même builder.
		/// </summary>
		public static GameTickPacket BuildPacket(FlatBufferBuilder b,
			ReadOnlySpan<RGBCar> cars, string[] names, int[] teams,
			in RGBBall ball, in TouchInfo touch,
			ReadOnlySpan<RGBPad> padsRlbotOrder, ReadOnlySpan<float> padRespawn,
			in GameInfoView game)
		{
			b.Clear();

			// --- joueurs ---
			var players = new Offset<PlayerInfo>[cars.Length];
			for (int i = 0; i < cars.Length; i++)
			{
				ref readonly RGBCar c = ref cars[i];
				StringOffset name = b.CreateString(names[i]);
				var (pitch, yaw, roll) = ToEuler(c.Forward, c.Right, c.Up);
				Offset<Physics> phys = Phys(b, c.Pos, c.Vel, c.AngVel, pitch, yaw, roll);
				Offset<ScoreInfo> score = ScoreInfo.CreateScoreInfo(b, 0, 0, 0, 0, 0, 0, 0);
				Offset<BoxShape> hitbox = BoxShape.CreateBoxShape(b, HitboxLength, HitboxWidth, HitboxHeight);

				PlayerInfo.StartPlayerInfo(b);
				PlayerInfo.AddPhysics(b, phys);
				PlayerInfo.AddScoreInfo(b, score);
				PlayerInfo.AddIsDemolished(b, c.IsDemoed != 0);
				PlayerInfo.AddHasWheelContact(b, c.IsOnGround != 0);
				PlayerInfo.AddIsSupersonic(b, c.IsSupersonic != 0);
				PlayerInfo.AddIsBot(b, true);
				PlayerInfo.AddJumped(b, c.HasJumped != 0);
				PlayerInfo.AddDoubleJumped(b, c.HasDoubleJumped != 0);
				PlayerInfo.AddName(b, name);
				PlayerInfo.AddTeam(b, teams[i]);
				PlayerInfo.AddBoost(b, (int)MathF.Round(c.Boost));
				PlayerInfo.AddHitbox(b, hitbox);
				PlayerInfo.AddHitboxOffset(b, Vector3.CreateVector3(b, HitboxOffset.X, HitboxOffset.Y, HitboxOffset.Z));
				PlayerInfo.AddSpawnId(b, i + 1);
				players[i] = PlayerInfo.EndPlayerInfo(b);
			}
			VectorOffset playersVec = GameTickPacket.CreatePlayersVector(b, players);

			// --- pads : RLBot donne le temps ÉCOULÉ depuis la prise (0 si actif) ---
			var pads = new Offset<BoostPadState>[padsRlbotOrder.Length];
			for (int i = 0; i < padsRlbotOrder.Length; i++)
			{
				ref readonly RGBPad p = ref padsRlbotOrder[i];
				bool active = p.IsActive != 0;
				float timer = active ? 0f : MathF.Max(0f, padRespawn[i] - p.Cooldown);
				pads[i] = BoostPadState.CreateBoostPadState(b, active, timer);
			}
			VectorOffset padsVec = GameTickPacket.CreateBoostPadStatesVector(b, pads);

			// --- balle ---
			Offset<Touch> touchOff = default;
			if (touch.Valid)
			{
				StringOffset tname = b.CreateString(touch.PlayerName ?? "");
				Touch.StartTouch(b);
				Touch.AddPlayerName(b, tname);
				Touch.AddGameSeconds(b, touch.GameSeconds);
				Touch.AddLocation(b, Vector3.CreateVector3(b, touch.Location.X, touch.Location.Y, touch.Location.Z));
				Touch.AddNormal(b, Vector3.CreateVector3(b, touch.Normal.X, touch.Normal.Y, touch.Normal.Z));
				Touch.AddTeam(b, touch.Team);
				Touch.AddPlayerIndex(b, touch.PlayerIndex);
				touchOff = Touch.EndTouch(b);
			}
			Offset<Physics> ballPhys = Phys(b, ball.Pos, ball.Vel, ball.AngVel, 0f, 0f, 0f);
			Offset<SphereShape> sphere = SphereShape.CreateSphereShape(b, 2f * 91.25f);
			BallInfo.StartBallInfo(b);
			BallInfo.AddPhysics(b, ballPhys);
			if (touch.Valid) BallInfo.AddLatestTouch(b, touchOff);
			BallInfo.AddShapeType(b, CollisionShape.SphereShape);
			BallInfo.AddShape(b, sphere.Value);
			Offset<BallInfo> ballOff = BallInfo.EndBallInfo(b);

			// --- partie ---
			Offset<GameInfo> gameOff = GameInfo.CreateGameInfo(b, game.SecondsElapsed, game.TimeRemaining,
				game.IsOvertime, false, game.IsRoundActive, game.IsKickoffPause, game.IsMatchEnded,
				GravityZ, 1f, game.FrameNum);

			var teamsArr = new[]
			{
				TeamInfo.CreateTeamInfo(b, 0, game.BlueScore),
				TeamInfo.CreateTeamInfo(b, 1, game.OrangeScore),
			};
			VectorOffset teamsVec = GameTickPacket.CreateTeamsVector(b, teamsArr);
			VectorOffset tilesVec = GameTickPacket.CreateTileInformationVector(b, Array.Empty<Offset<DropshotTile>>());

			b.Finish(GameTickPacket.CreateGameTickPacket(b, playersVec, padsVec, ballOff, gameOff, tilesVec, teamsVec).Value);
			return GameTickPacket.GetRootAsGameTickPacket(b.DataBuffer);
		}

		// ------------------------------------------------------------------ BallPrediction

		/// <summary>
		/// Prédiction au format RLBot v4 : <paramref name="count"/> tranches, une toutes les
		/// <paramref name="ticksPerSlice"/> ticks (2 → 60 Hz, 360 tranches = 6 s).
		/// <paramref name="ring"/>[k] = état de la balle au tick <c>now + 1 + k</c>.
		/// </summary>
		public static ArraySegment<byte> BuildPrediction(FlatBufferBuilder b, PredictionRing ring,
			float nowSeconds, int count, int ticksPerSlice)
		{
			b.Clear();
			var slices = new Offset<PredictionSlice>[count];
			for (int i = 0; i < count; i++)
			{
				int k = (i + 1) * ticksPerSlice - 1;
				ref readonly PredictionNative.RSBallState s = ref ring[k];
				Offset<Physics> phys = Phys(b, s.Pos, s.Vel, s.AngVel, 0f, 0f, 0f);
				slices[i] = PredictionSlice.CreatePredictionSlice(b, nowSeconds + (k + 1) / 120f, phys);
			}
			VectorOffset vec = BallPrediction.CreateSlicesVector(b, slices);
			b.Finish(BallPrediction.CreateBallPrediction(b, vec).Value);
			ByteBuffer bb = b.DataBuffer;
			return bb.ToArraySegment(bb.Position, bb.Length - bb.Position);
		}
	}
}
