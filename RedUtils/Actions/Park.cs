using System;
using RedUtils.Math;
using RLBotDotNet;

namespace RedUtils
{
	/// <summary>
	/// Réglages de la manœuvre « se garer » (<see cref="Park"/>). Les tests vivent dans
	/// <c>tests/parking/</c> (banc hors jeu <c>ParkBench</c>).
	/// </summary>
	public sealed class ParkParams
	{
		// --- Tolérances : ce qu'on appelle « garé » ---
		/// <summary>Écart de position toléré (uu, au sol).</summary>
		public float PosTolerance = 100f;
		/// <summary>Écart de cap toléré (deg).</summary>
		public float YawToleranceDeg = 10f;
		/// <summary>Vitesse sous laquelle la voiture est considérée arrêtée (uu/s).</summary>
		public float StopSpeed = 50f;
		/// <summary>Hystérésis de sortie de l'état garé : on ne repart que si l'écart dépasse la tolérance
		/// multipliée par ce facteur (sinon la voiture tremble au bord de la tolérance).</summary>
		public float HoldRelease = 1.6f;

		// --- Vitesse ---
		/// <summary>Décélération supposée pour le profil de vitesse (uu/s²). Le frein vaut 3500 ; la marge
		/// absorbe le temps de réaction et les virages.</summary>
		public float BrakeDecel = 2200f;
		/// <summary>Décélération du profil à basse vitesse (uu/s²) : plus douce, pour s'arrêter pile.</summary>
		public float FineDecel = 1400f;
		/// <summary>Sous cette vitesse, le profil utilise <see cref="FineDecel"/>.</summary>
		public float FineSpeed = 900f;
		/// <summary>Gain du régulateur de vitesse : écart de vitesse (uu/s) qui donne le throttle plein.</summary>
		public float SpeedGain = 120f;
		/// <summary>Vitesse max en marche arrière (uu/s).</summary>
		public float MaxReverseSpeed = 1000f;

		// --- Ligne d'arrivée ---
		/// <summary>Avance (uu) du point visé sur la ligne (pure pursuit), proportionnelle à la vitesse.</summary>
		public float LookaheadMin = 150f;
		public float LookaheadMax = 900f;
		public float LookaheadPerSpeed = 0.35f;
		/// <summary>Entrée en mode ligne : écart latéral (uu) et de cap (deg) maximum. Près de la cible
		/// (<see cref="NearRadius"/>), l'écart latéral admis est <see cref="LineEnterLateralNear"/>.</summary>
		public float LineEnterLateral = 200f;
		public float LineEnterLateralNear = 350f;
		public float LineEnterYawDeg = 35f;
		/// <summary>Sortie du mode ligne (hystérésis).</summary>
		public float LineExitLateral = 450f;
		public float LineExitYawDeg = 60f;
		/// <summary>Créneau sur la ligne : vitesse minimum tenue tant que cap ou écart latéral ne sont pas
		/// bons (la voiture ne tourne pas à l'arrêt), et demi-largeur de la bande (uu, le long de la ligne)
		/// au bord de laquelle la marche s'inverse.</summary>
		public float ShuffleSpeed = 250f;
		public float ShuffleBand = 70f;
		/// <summary>Sur la ligne, le point visé est au moins à ce multiple de l'écart latéral (et la bande de
		/// créneau aussi large) : sinon le braquage sature, chaque passe arrière défait la passe avant et
		/// l'écart latéral ne se résorbe jamais. Avec ça, la voiture recule assez pour revenir sur la ligne,
		/// puis repart droit vers la cible.</summary>
		public float LateralLookFactor = 2.5f;

		// --- Demi-tour sur place (créneau braqué) ---
		/// <summary>Zone « près de la cible » (uu) où l'on se retourne sur place au lieu de manœuvrer, et
		/// rayon de sortie (hystérésis).</summary>
		public float NearRadius = 400f;
		public float NearExit = 700f;
		/// <summary>Vitesse sous laquelle on peut entrer dans la zone près de la cible.</summary>
		public float NearSpeed = 700f;
		/// <summary>Vitesse des passes du demi-tour sur place (uu/s) et demi-largeur (uu) de la bande
		/// autour de la cible au bord de laquelle on change de marche.</summary>
		public float TurnSpeed = 450f;
		public float TurnBand = 90f;

		// --- Approche ---
		/// <summary>« Bon côté » : la cible est devant le long de la ligne d'au moins
		/// GoodSideLateral × |écart latéral| + GoodSideMin (uu) — on a la place de rejoindre la ligne.</summary>
		public float GoodSideLateral = 1.5f;
		public float GoodSideMin = 200f;
		/// <summary>Approche en marche arrière : cap à moins de cet écart (deg) de la direction voulue,
		/// cible derrière la voiture, à moins de cette distance (uu).</summary>
		public float ReverseMaxYawDeg = 60f;
		public float ReverseMaxDistance = 2000f;
		/// <summary>Sortie de la marche arrière (hystérésis) : sans elle, la marche arrière fait tourner le
		/// cap jusqu'au seuil, la marche avant le ramène, et la voiture se fige au seuil.</summary>
		public float ReverseExitYawDeg = 85f;
		/// <summary>Gain de braquage : angle (rad) × gain, borné à ±1.</summary>
		public float SteerGain = 3f;
		/// <summary>Frein à main au-dessus de cet angle (rad) vers le point visé, et de cette vitesse.</summary>
		public float HandbrakeAngle = 1.4f;
		public float HandbrakeSpeed = 700f;
		/// <summary>Vitesse max quand le point visé est derrière (virage serré).</summary>
		public float BehindSpeed = 900f;
		/// <summary>Boost si permis, quand la vitesse visée dépasse la vitesse actuelle de ce seuil et qu'on
		/// est aligné.</summary>
		public float BoostMargin = 300f;
		public float BoostMaxAngle = 0.3f;
		public bool UseBoost = true;

		public ParkParams Clone() => (ParkParams)MemberwiseClone();
	}

	/// <summary>
	/// Contrôleur « se garer » : amener la voiture à l'arrêt sur une position, nez dans une direction
	/// donnée, avec les tolérances de <see cref="ParkParams"/>. Indépendant de RUBot (les mêmes entrées
	/// que le paquet RLBot), pour pouvoir le faire tourner dans le banc hors jeu.
	///
	/// <para><b>Ligne d'arrivée</b> : la droite qui passe par la cible dans la direction voulue. Une voiture
	/// qui la suit en freinant arrive au point, dans le bon sens, à vitesse nulle.</para>
	/// <list type="number">
	/// <item><b>Approche</b>. Trois cas :
	///   <list type="bullet">
	///   <item><b>bon côté</b> (la cible est assez loin devant, le long de la ligne) : marche avant vers un
	///   point de la ligne en amont de la cible (pure pursuit) — on arrive aligné ;</item>
	///   <item><b>déjà orienté, cible derrière</b> : marche arrière vers la ligne ;</item>
	///   <item><b>sinon</b> : droit sur la cible en freinant pour s'y arrêter, puis demi-tour sur place.
	///   Pas de grande boucle : les cibles de placement sont souvent dos à un mur ou au but, sans la place
	///   d'en faire une.</item>
	///   </list>
	/// Vitesse plafonnée par la distance de freinage et par le rayon de virage.</item>
	/// <item><b>Demi-tour sur place</b> (près de la cible, cap trop faux) : allers-retours avant/arrière,
	/// braquage opposé à chaque passe — chaque passe tourne la voiture du même côté, le déplacement net est
	/// presque nul.</item>
	/// <item><b>Ligne</b> (près de la ligne, cap correct à <see cref="ParkParams.LineEnterYawDeg"/> près) :
	/// marche avant ou arrière selon le côté de la cible, profil de freinage jusqu'à zéro, braquage vers un
	/// point de la ligne ; petits allers-retours tant que cap ou écart latéral ne sont pas bons.</item>
	/// <item><b>Garé</b> : position et cap dans les tolérances, on annule la vitesse.</item>
	/// </list>
	/// </summary>
	public sealed class ParkController
	{
		public enum Phase { Air, Wall, Approach, Reverse, Turn, Line, Parked }

		public readonly ParkParams P;
		public Phase State { get; private set; } = Phase.Approach;
		/// <summary>Garé : dans les tolérances et arrêté.</summary>
		public bool IsParked { get; private set; }
		/// <summary>Dernier point visé (debug).</summary>
		public Vec3 Aim { get; private set; }
		/// <summary>Distance au point et écart de cap (deg, signé, + = la direction voulue est à droite).</summary>
		public float Distance { get; private set; }
		public float YawErrorDeg { get; private set; }

		/// <summary>Marche courante (ligne, demi-tour) : +1 avant, −1 arrière.</summary>
		private int _gear = 1;

		private const float Deg = MathF.PI / 180f;

		public ParkController(ParkParams p = null)
		{
			P = p ?? new ParkParams();
		}

		/// <summary>Entrées du tick, pour se garer en <paramref name="target"/>, nez vers
		/// <paramref name="direction"/> (au sol, z ignoré).</summary>
		public Controller Step(Car car, Vec3 target, Vec3 direction, float dt)
		{
			var c = new Controller();
			Vec3 d = direction.FlatNorm();
			if (d.Length() < 0.5f) d = car.Forward.FlatNorm();
			Vec3 perp = new Vec3(-d.y, d.x, 0f);

			Vec3 rel = (target - car.Location).Flatten();
			float dist = rel.Length();
			// Le long de la ligne : > 0 = la cible est devant nous dans la direction voulue (bon côté).
			float along = rel.Dot(d);
			// Écart latéral à la ligne.
			float lateral = -rel.Dot(perp);
			Vec3 dLocal = car.Local(d);
			float yawErr = MathF.Atan2(dLocal.y, dLocal.x);
			float vFwd = car.Velocity.Dot(car.Forward);
			float speed = car.Velocity.FlatLen();
			Vec3 tLocal = car.Local(rel);

			Distance = dist;
			YawErrorDeg = yawErr / Deg;

			if (!car.IsGrounded)
			{
				// En l'air (rebond, chute) : se poser à plat, nez dans le sens du déplacement.
				State = Phase.Air;
				IsParked = false;
				Vec3 face = speed > 300f ? car.Velocity.FlatNorm() : (dist > 1f ? rel / dist : d);
				Recover(car, face, ref c);
				return c;
			}

			if (car.Up.z < 0.8f)
			{
				// Sur un mur ou une courbe : redescendre, nez vers le sol.
				State = Phase.Wall;
				IsParked = false;
				Vec3 down = car.Local(-Vec3.Up);
				c.Steer = Utils.Cap(MathF.Atan2(down.y, down.x) * P.SteerGain, -1f, 1f);
				c.Throttle = 1f;
				return c;
			}

			// --- Garé ? (hystérésis de sortie) ---
			bool inTol = dist < P.PosTolerance && MathF.Abs(yawErr) < P.YawToleranceDeg * Deg;
			bool inRelease = dist < P.PosTolerance * P.HoldRelease && MathF.Abs(yawErr) < P.YawToleranceDeg * P.HoldRelease * Deg;
			if (State == Phase.Parked ? inRelease : inTol && speed < P.ShuffleSpeed)
			{
				State = Phase.Parked;
				IsParked = speed < P.StopSpeed;
				Aim = target;
				c.Throttle = Utils.Cap(-vFwd / P.SpeedGain, -1f, 1f);
				return c;
			}
			IsParked = false;

			bool near = State is Phase.Turn or Phase.Line ? dist < P.NearExit : dist < P.NearRadius && speed < P.NearSpeed;

			// --- Ligne (hystérésis) ---
			float enterLat = near ? P.LineEnterLateralNear : P.LineEnterLateral;
			bool lineOk = State == Phase.Line
				? MathF.Abs(lateral) < P.LineExitLateral && MathF.Abs(yawErr) < P.LineExitYawDeg * Deg
				: MathF.Abs(lateral) < enterLat && MathF.Abs(yawErr) < P.LineEnterYawDeg * Deg;
			if (lineOk)
			{
				if (State != Phase.Line)
					_gear = along >= 0f ? 1 : -1;
				State = Phase.Line;
				LineDrive(car, d, target, along, lateral, yawErr, vFwd, ref c);
				return c;
			}

			// --- Demi-tour sur place, près de la cible ---
			if (near)
			{
				if (State != Phase.Turn)
					_gear = tLocal.x >= 0f ? 1 : -1;
				State = Phase.Turn;
				TurnInPlace(car, target, tLocal, yawErr, vFwd, ref c);
				return c;
			}

			// --- Approche ---
			bool goodSide = along > P.GoodSideLateral * MathF.Abs(lateral) + P.GoodSideMin;
			bool reverse = State == Phase.Reverse
				? !goodSide && MathF.Abs(yawErr) < P.ReverseExitYawDeg * Deg && tLocal.x < 50f && dist < P.ReverseMaxDistance * 1.2f
				: !goodSide && MathF.Abs(yawErr) < P.ReverseMaxYawDeg * Deg && tLocal.x < 0f && dist < P.ReverseMaxDistance;
			if (reverse)
			{
				State = Phase.Reverse;
				ReverseApproach(car, d, target, along, dist, vFwd, ref c);
			}
			else
			{
				State = Phase.Approach;
				ForwardApproach(car, d, target, along, goodSide, dist, vFwd, speed, ref c);
			}
			return c;
		}

		/// <summary>Vitesse depuis laquelle on peut encore s'arrêter sur <paramref name="remaining"/> uu.</summary>
		private float StopProfile(float remaining, float currentSpeed)
		{
			float decel = MathF.Abs(currentSpeed) > P.FineSpeed ? P.BrakeDecel : P.FineDecel;
			return MathF.Sqrt(2f * decel * MathF.Max(remaining, 0f));
		}

		/// <summary>Sur la ligne : marche avant/arrière vers la cible, freinage jusqu'à zéro.</summary>
		private void LineDrive(Car car, Vec3 d, Vec3 target, float along, float lateral, float yawErr, float vFwd, ref Controller c)
		{
			// Créneau nécessaire tant que le cap ou l'écart latéral n'est pas bon : à l'arrêt la voiture ne
			// peut corriger ni l'un ni l'autre, il faut rouler.
			bool settled = MathF.Abs(yawErr) < P.YawToleranceDeg * Deg && MathF.Abs(lateral) < P.PosTolerance * 0.6f;
			float latLook = MathF.Abs(lateral) * P.LateralLookFactor;
			float band = settled ? 0f : MathF.Max(P.ShuffleBand, latLook);
			if (_gear > 0 && along < -band) _gear = -1;
			else if (_gear < 0 && along > band) _gear = 1;

			float vWant = StopProfile(along * _gear, vFwd);
			if (!settled) vWant = MathF.Max(vWant, P.ShuffleSpeed);
			vWant = MathF.Min(vWant, _gear > 0 ? Car.MaxSpeed : P.MaxReverseSpeed);

			float look = MathF.Max(Utils.Cap(MathF.Abs(vFwd) * P.LookaheadPerSpeed, P.LookaheadMin, P.LookaheadMax), latLook);
			Vec3 onLine = target - d * along;   // projection de la voiture sur la ligne
			Aim = onLine + d * (look * _gear);
			SteerAndThrottle(car, Aim, _gear, vWant, vFwd, ref c);
		}

		/// <summary>
		/// Demi-tour sur place : passes avant/arrière autour de la cible, braquage vers la direction voulue
		/// (inversé en marche arrière, où le nez part du côté opposé au braquage).
		/// </summary>
		private void TurnInPlace(Car car, Vec3 target, Vec3 tLocal, float yawErr, float vFwd, ref Controller c)
		{
			if (_gear > 0 && tLocal.x < -P.TurnBand) _gear = -1;
			else if (_gear < 0 && tLocal.x > P.TurnBand) _gear = 1;

			float sign = yawErr >= 0f ? 1f : -1f;
			c.Steer = _gear > 0 ? sign : -sign;
			float v = _gear * vFwd;   // vitesse dans le sens de la marche
			c.Throttle = _gear * Utils.Cap((P.TurnSpeed - v) / P.SpeedGain, -1f, 1f);
			Aim = target;
		}

		/// <summary>Marche arrière vers la ligne, la cible derrière nous.</summary>
		private void ReverseApproach(Car car, Vec3 d, Vec3 target, float along, float dist, float vFwd, ref Controller c)
		{
			float look = Utils.Cap(MathF.Abs(vFwd) * P.LookaheadPerSpeed, P.LookaheadMin, P.LookaheadMax);
			Vec3 onLine = target - d * along;
			// La cible est du côté −d : on vise un point de la ligne entre notre projection et elle.
			Vec3 aim = onLine + d * MathF.Max(along, -look);
			Aim = aim;
			float vWant = MathF.Min(StopProfile(dist, vFwd), P.MaxReverseSpeed);
			SteerAndThrottle(car, aim, -1, vWant, vFwd, ref c);
		}

		/// <summary>Marche avant : vers la ligne en amont de la cible (bon côté), sinon droit sur la cible.</summary>
		private void ForwardApproach(Car car, Vec3 d, Vec3 target, float along, bool goodSide, float dist,
			float vFwd, float speed, ref Controller c)
		{
			Vec3 aim;
			float pathLen;
			if (goodSide)
			{
				float look = Utils.Cap(speed * P.LookaheadPerSpeed, P.LookaheadMin, P.LookaheadMax);
				Vec3 onLine = target - d * along;
				aim = onLine + d * MathF.Min(look, along);
				pathLen = (aim - car.Location).Flatten().Length() + (target - aim).Flatten().Length();
			}
			else
			{
				aim = target;
				pathLen = dist;
			}
			Aim = aim;

			Vec3 aimLocal = car.Local((aim - car.Location).Flatten());
			float angle = MathF.Atan2(aimLocal.y, aimLocal.x);

			// Vitesse : de quoi s'arrêter sur la cible au bout du chemin, et tourner vers le point visé.
			float vWant = StopProfile(pathLen - P.PosTolerance * 0.5f, vFwd);
			float aimDist = MathF.Max((aim - car.Location).Flatten().Length(), 1f);
			float sinA = MathF.Abs(MathF.Sin(angle));
			if (MathF.Abs(angle) >= MathF.PI / 2f)
				vWant = MathF.Min(vWant, P.BehindSpeed);
			else if (sinA > 0.05f)
				vWant = MathF.Min(vWant, MathF.Max(Drive.SpeedFromTurnRadius(aimDist / (2f * sinA)), 500f));
			vWant = MathF.Min(vWant, Car.MaxSpeed);

			c.Steer = Utils.Cap(angle * P.SteerGain, -1f, 1f);
			c.Throttle = Utils.Cap((vWant - vFwd) / P.SpeedGain, -1f, 1f);
			c.Boost = P.UseBoost && vWant - vFwd > P.BoostMargin && MathF.Abs(angle) < P.BoostMaxAngle && vFwd < 2250f;
			c.Handbrake = MathF.Abs(angle) > P.HandbrakeAngle && speed > P.HandbrakeSpeed;
		}

		/// <summary>Braquage vers <paramref name="aim"/> dans le sens de <paramref name="gear"/>, et throttle
		/// pour tenir <paramref name="vWant"/> dans ce sens.</summary>
		private void SteerAndThrottle(Car car, Vec3 aim, int gear, float vWant, float vFwd, ref Controller c)
		{
			Vec3 aimLocal = car.Local((aim - car.Location).Flatten());
			if (gear > 0)
			{
				c.Steer = Utils.Cap(MathF.Atan2(aimLocal.y, aimLocal.x) * P.SteerGain, -1f, 1f);
				c.Throttle = Utils.Cap((vWant - vFwd) / P.SpeedGain, -1f, 1f);
			}
			else
			{
				// En marche arrière le nez part du côté opposé au braquage : viser avec l'arrière.
				c.Steer = Utils.Cap(MathF.Atan2(aimLocal.y, -aimLocal.x) * P.SteerGain, -1f, 1f);
				c.Throttle = -Utils.Cap((vWant + vFwd) / P.SpeedGain, -1f, 1f);
			}
		}

		/// <summary>Atterrissage : roues vers le bas, nez dans <paramref name="face"/>.</summary>
		private static void Recover(Car car, Vec3 face, ref Controller c)
		{
			Vec3 fLocal = car.Local(face);
			Vec3 upLocal = car.Local(Vec3.Up);
			Vec3 w = car.Local(car.AngularVelocity);
			float pitch = MathF.Atan2(fLocal.z, fLocal.x);
			float yaw = MathF.Atan2(fLocal.y, fLocal.x);
			float roll = MathF.Atan2(upLocal.y, upLocal.z);
			c.Pitch = Pd(pitch, w.y * 0.2f);
			c.Yaw = Pd(yaw, -w.z * 0.15f);
			c.Roll = Pd(roll, w.x * 0.25f);
		}

		private static float Pd(float angle, float rate) =>
			Utils.Cap(MathF.Pow(35f * (angle + rate), 3f) / 10f, -1f, 1f);
	}

	/// <summary>
	/// Action RedUtils : se garer en <see cref="Target"/>, nez vers <see cref="Direction"/>, et y rester.
	/// <code>
	/// Action = new Park(Me, poste, directionVoulue);
	/// </code>
	/// <para>Loin de la cible (au-delà de <see cref="HandoverDistance"/>), le trajet se fait avec
	/// <see cref="Drive"/> (dont la prise de vitesse en chaindash) ; plus près, <see cref="ParkController"/>
	/// prend la main pour freiner, s'aligner et s'arrêter. Ne se termine pas d'elle-même : comme
	/// <c>Cover</c>, c'est la stratégie qui en sort. <see cref="IsParked"/> dit si la voiture est garée.
	/// Cible et direction sont mutables (la stratégie les déplace sans recréer l'action).</para>
	/// </summary>
	public sealed class Park : IAction
	{
		public bool Finished => false;
		public bool Interruptible => _drive == null || _drive.Interruptible;

		public Vec3 Target;
		public Vec3 Direction;
		public bool AllowBoost;
		public ParkController Controller => _ctl;
		public bool IsParked => _drive == null && _ctl.IsParked;

		/// <summary>Distance (uu) au-delà de laquelle on roule avec Drive. Assez pour freiner depuis 2300
		/// (≈ 1200 uu à la décélération du profil) et s'aligner.</summary>
		public const float HandoverDistance = 2800f;
		/// <summary>Hystérésis : on ne rend la main à Drive qu'au-delà de cette distance.</summary>
		public const float HandbackDistance = 3600f;

		private readonly ParkController _ctl;
		private Drive _drive;
		private float _lastTime = -1f;

		public Park(Car car, Vec3 target, Vec3 direction, bool allowBoost = false, ParkParams p = null)
		{
			Target = target;
			Direction = direction;
			AllowBoost = allowBoost;
			var prm = (p ?? new ParkParams()).Clone();
			prm.UseBoost = allowBoost;
			_ctl = new ParkController(prm);
			if (car.Location.FlatDist(target) > HandoverDistance)
				_drive = new Drive(car, target, Car.MaxSpeed, allowDodges: true, wasteBoost: allowBoost);
		}

		public void Run(RUBot bot)
		{
			float now = Game.Time;
			float dt = _lastTime < 0f || now <= _lastTime ? 1f / 120f : now - _lastTime;
			_lastTime = now;

			float dist = bot.Me.Location.FlatDist(Target);
			if (_drive != null && dist < HandoverDistance && _drive.Interruptible)
				_drive = null;
			else if (_drive == null && dist > HandbackDistance && bot.Me.IsGrounded)
				_drive = new Drive(bot.Me, Target, Car.MaxSpeed, allowDodges: true, wasteBoost: AllowBoost);

			if (_drive != null)
			{
				_drive.Target = Target;
				_drive.Run(bot);
				return;
			}
			bot.Controller = _ctl.Step(bot.Me, Target, Direction, dt);
		}
	}
}
