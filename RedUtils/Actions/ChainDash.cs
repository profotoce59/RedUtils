using System;
using RedUtils.Math;
using RLBotDotNet;

namespace RedUtils
{
	/// <summary>
	/// Réglages du chaindash. Les défauts du code sont ceux retenus par les tests
	/// (<c>tests/chaindashes</c> : banc RocketGPU hors jeu et GoToBot en jeu, journal dans
	/// <c>tests/chaindashes/ChainDash/JOURNAL.md</c>). Un bot peut s'en servir tels quels
	/// (<c>new ChainDash(cible)</c>) ou passer les siens.
	///
	/// <para>Les durées sont en <b>ticks à 120 Hz</b> (converties en secondes par le contrôleur, qui
	/// marche donc aussi à 60 Hz). Les angles en degrés. Les booléens sont des 0/1.</para>
	/// </summary>
	public sealed class ChainDashParams
	{
		// --- Déclenchement de la chaîne (au sol) ---
		/// <summary>0 : pas de dash du tout, conduite au sol + boost (la ligne de base du banc).
		/// Pas cherché.</summary>
		public float Enabled = 1;
		/// <summary>Le saut d'entrée attend que la voiture soit posée : |vz| sous ce seuil (uu/s). En jeu,
		/// juste après un state setting, elle rebondit encore (vz +2 à +3) : sauter tout de suite la met
		/// 1 uu plus haut au contact et le dodge n'est pas rendu (l'entrée est au seuil).</summary>
		public float EntrySettleVz = 1;
		/// <summary>… pendant au moins ce nombre de ticks d'affilée. 8 ticks : pire (43 enchaînés au lieu de
		/// 55 sur les coups d'envoi), la voiture accélère pendant l'attente et l'entrée n'est plus celle de
		/// Titan. 1 par défaut.</summary>
		public float EntrySettleTicks = 1;
		/// <summary>Écart de cap max (deg) entre le nez et la cible pour lancer une chaîne.</summary>
		public float StartMaxAngleDeg = 15;
		/// <summary>Au-dessus de cette vitesse, on ne dashe plus. Titan continue à 2300 : 2400 = jamais
		/// (consigne de Romain : enchaîner d'abord, la vitesse importe peu).</summary>
		public float StopSpeed = 2400;
		/// <summary>Distance restante (uu) sous laquelle on ne lance plus de dash.</summary>
		public float MinDistance = 30;

		/// <summary>Latence d'entrée attendue (ticks) entre la décision et son application en jeu, en plus
		/// du tick normal. Le contrôleur décide sur l'état extrapolé d'autant (roulis, nez), lit la courbe
		/// de Titan d'autant en avance et avance d'autant le dodge d'entrée. 0 par défaut : à 120 Hz (jeu à
		/// 120 FPS), la trace en jeu colle au banc sans latence ; le « 1 tick » mesuré avant venait d'un
		/// jeu limité à 60 FPS (bot à 60 Hz).</summary>
		public float LatencyTicks = 0;

		// --- Entrée (départ arrêté) : la séquence de Titan, replay 2875 ---
		/// <summary>Durée d'appui du saut d'entrée : un tout petit saut (Titan : une frame).</summary>
		public float EntryJumpTicks = 2;
		/// <summary>Délai minimal (ticks) entre le début du saut et le dodge d'entrée. Titan : ≈ 0,625 s,
		/// soit 75 ticks (dodge tard dans la frame 0,60-0,63 du replay 2875).</summary>
		public float EntryDodgeTicks = 75;
		/// <summary>Sans suivi de courbe (départ lancé) : délai minimal et hauteur du dodge d'entrée.</summary>
		public float EntryFixedDodgeTicks = 12;
		public float EntryFixedDodgeZ = 54;
		/// <summary>Dodge d'entrée en descente seulement (un dodge en montée fait planer). Pas cherché.</summary>
		public float EntryWaitFall = 1;
		/// <summary>Hauteur (centre) sous laquelle part le dodge d'entrée. Titan : z ≈ 64 à vz ≈ −200. Avec
		/// le suivi de courbe, c'est l'instant (<see cref="EntryDodgeTicks"/>) qui décide ; ceci n'est
		/// qu'un garde-fou.</summary>
		public float EntryDodgeZ = 72;
		/// <summary>Montée : nez visé (Titan pique jusqu'à −22° au sommet).</summary>
		public float EntryUpPitchDeg = -22;
		/// <summary>Montée : roulis visé, du côté OPPOSÉ au dodge d'entrée (Titan : bascule à droite,
		/// +19° au sommet). Consigne : le PD d'attitude n'atteint que ≈ 85 % de la cible.</summary>
		public float EntryUpRollDeg = 22;
		/// <summary>Boost d'entrée seulement quand vz passe sous cette valeur (Titan : pas de boost à la
		/// montée, boost de t ≈ 0,33 s — vz ≈ +90 — jusqu'au dodge : ≈ 9-10 de boost).</summary>
		public float EntryBoostVz = 100;
		/// <summary>Relance d'une chaîne cassée à haute vitesse : au-dessus de cette vitesse (uu/s), l'entrée
		/// garde throttle et boost pendant toute la montée (à l'arrêt, Titan ne pousse qu'au sommet ; lancé
		/// à 1500, monter 40 ticks sans rien pousser coûte plus que le dash ne rapporte). 9999 = jamais.
		/// 1500 (5 déc. 2026) : supersonique 13/13 coups d'envoi sur les tests longs.</summary>
		public float EntryPushSpeed = 1500;
		/// <summary>Pas de nouvelle entrée (grand saut) au-dessus de cette vitesse : au sol, throttle seul
		/// tient 2300 ; le saut n'apporte rien et fait décoller. Les dashes d'une chaîne en cours ne sont
		/// pas concernés (<see cref="StopSpeed"/>). 9999 = jamais.</summary>
		public float EntryMaxSpeed = 2200;
		/// <summary>Descente : nez visé au dodge (Titan : remonte de −22° à −10°).</summary>
		public float EntryPitchDeg = -10;
		/// <summary>Descente : roulis visé (air roll), du côté opposé au dodge (Titan : +31° au dodge).
		/// Consigne : 40 donne ≈ 34° réels. Sous ≈ 30° réels, la voiture ne retouche pas par les roues
		/// (RocketGPU, l'entrée est au seuil).</summary>
		public float EntryRollDeg = 32;
		/// <summary>PD d'attitude de l'entrée (nez et roulis) : écart (deg) qui donne le stick plein. Le
		/// PD d'AimAt est trop mou (nez −14° et roulis 29° au dodge pour des cibles −10° et 40°) ; Titan
		/// arrive au dodge à −10° / +31° en relevant le nez à +115 °/s.</summary>
		public float EntryAttSpanDeg = 10;
		/// <summary>Amortissement du PD d'entrée (s) : stick = (écart − vitesse × Kd) / span.</summary>
		public float EntryAttKd = 0.08f;
		/// <summary>1 : pendant l'entrée, le nez et le roulis suivent la courbe de Titan (replay 2875,
		/// <see cref="ChainDashController.TitanEntryPitch"/>) instant par instant, vitesses comprises, au
		/// lieu des deux consignes fixes montée / descente. But : arriver au dodge dans l'état de Titan
		/// (nez −10° en remontée, roulis +31° en hausse), celui depuis lequel RocketGPU reproduit ses 7
		/// dodges.</summary>
		public float EntryTrack = 1;
		/// <summary>Le suivi de courbe ne s'applique que si la vitesse au saut est sous ce seuil (uu/s) :
		/// la courbe vient d'un départ arrêté (Titan à 13 uu/s). Au-dessus : consignes fixes.</summary>
		public float EntryTrackMaxSpeed = 0;
		/// <summary>Suivi de courbe : écart (deg) qui donne le stick plein.</summary>
		public float EntryTrackSpanDeg = 3;
		/// <summary>Suivi de courbe : poids de l'écart de vitesse (s).</summary>
		public float EntryTrackKd = 0.15f;
		/// <summary>Côté du dodge d'entrée quand la cible est dans l'axe : −1 gauche (Titan). Pas cherché.</summary>
		public float EntrySide = -1;
		/// <summary>Stick de tangage (cancel) tenu après le dodge d'entrée jusqu'au contact. Plein (1) :
		/// la voiture se pose à z ≈ 29, nez −10°, roulis −21°, dodge rendu (comme Titan).</summary>
		public float EntryCancel = 0.8f;

		// --- Chaîne : redash dès que la voiture quitte le sol après un contact ---
		/// <summary>Ticks en l'air, après le contact qui a rendu le dodge, avant de redasher (Titan : 0
		/// la plupart du temps).</summary>
		public float ReDashDelayTicks = 0;
		/// <summary>Stick de dodge diagonal sous <see cref="FastSpeed"/> (0 = avant, 90 = côté).</summary>
		public float DodgeAngleDeg = 45;
		/// <summary>Stick de dodge au-dessus de <see cref="FastSpeed"/> : plus latéral, moins de couple de
		/// tangage. Près de 2300 la composante avant ne rapporte plus et fait piquer le nez, la voiture
		/// décolle (RocketGPU : 4 dashes à 45° partout, 7 avec 75° au-dessus de 1500). Titan dodge
		/// purement latéral par moments à haute vitesse.</summary>
		public float DodgeAngleFastDeg = 65;
		/// <summary>Vitesse (uu/s) au-dessus de laquelle on passe à <see cref="DodgeAngleFastDeg"/>.</summary>
		public float FastSpeed = 1500;
		/// <summary>Stick de dodge au supersonique (au-dessus de <see cref="SupersonicDashSpeed"/>). Titan,
		/// une fois à 2300, continue la chaîne en dashes purement latéraux (85-105°, replays 2875 et 669) :
		/// la composante avant ne rapporte plus rien et fait pivoter la voiture (65° à 2297 : lacet de
		/// 70°, puis glissade 2300 → 1500 sur 1620 long).</summary>
		public float DodgeAngleSupersonicDeg = 90;
		/// <summary>Vitesse (uu/s) au-dessus de laquelle on passe à <see cref="DodgeAngleSupersonicDeg"/>.
		/// 9999 = jamais.</summary>
		public float SupersonicDashSpeed = 2150;
		/// <summary>Côté du redash : si |roulis| ≥ ce seuil (deg), côté OPPOSÉ à la pente (l'arrière du
		/// côté bas a touché) ; sinon <see cref="SideRateDps"/>.</summary>
		public float SideTiltDeg = 8;
		/// <summary>Si la voiture est à peu près à plat mais roule à plus de ce seuil (deg/s), on dodge
		/// dans le sens où elle roule (Titan amplifie le balancement) ; sinon on alterne.</summary>
		public float SideRateDps = 60;
		/// <summary>Angle du stick de dash quand la voiture est presque à plat (|roulis| &lt;
		/// <see cref="SideTiltDeg"/>). Banc fidèle (4489, 120) : un dash diagonal depuis le plat fait
		/// piquer le nez à −15°, la voiture rebondit sur l'avant et s'envole. Titan dashe parfois
		/// purement de côté (90°), sans couple de tangage.</summary>
		public float DodgeAngleFlatDeg = 90;
		/// <summary>Le dash latéral « à plat » (<see cref="DodgeAngleFlatDeg"/>) ne s'applique que sous ce
		/// roulis (deg)… Le 3e dash de chaque coup d'envoi part à 3-6° : en latéral il n'apporte que
		/// +120-150 uu/s, Titan le fait en diagonale (+450-500).</summary>
		public float FlatAngleTiltDeg = 8;
		/// <summary>… et seulement si la voiture roule moins vite que ceci (deg/s). Titan dashe en
		/// diagonale à plat quand elle roule vite (2875, 0,93 s : +309 °/s). 10000 = sans condition.</summary>
		public float FlatAngleMaxRateDps = 10000;
		/// <summary>1 : dash « à plat » en diagonale comme Titan. Décollée presque à plat (|roulis| &lt;
		/// <see cref="FlatAngleTiltDeg"/>), la voiture attend d'avoir commencé à basculer du côté du dash
		/// (<see cref="FlatDashMinRollDeg"/>) avec le nez remonté (<see cref="FlatDashMinNoseDeg"/>), puis dashe
		/// en diagonale. Rejoué depuis l'état réel du bot (6 coups d'envoi) : le premier tick qui remplit ces
		/// deux conditions réussit toujours ; dasher dès le décollage fait piquer le nez et décoller.
		/// 0 : dash latéral immédiat (<see cref="DodgeAngleFlatDeg"/>).</summary>
		public float FlatDiagonal = 1;
		/// <summary>Roulis minimal (deg) du côté du dash avant le dash diagonal à plat.</summary>
		public float FlatDashMinRollDeg = 0.5f;
		/// <summary>Nez minimal (deg) avant le dash diagonal à plat (−12 : au-dessous, il pique et décolle).</summary>
		public float FlatDashMinNoseDeg = -11.5f;
		/// <summary>Attente maximale (ticks) ; au-delà, dash latéral (<see cref="DodgeAngleFlatDeg"/>).</summary>
		public float FlatWaitTicks = 10;
		/// <summary>À plat : 0 = dash dans le sens où la voiture roule (amplifie le balancement), 1 = à
		/// contre-sens (le freine).</summary>
		public float FlatCounterRoll = 0;
		/// <summary>Steer du côté du dernier dash pendant ce nombre de ticks après lui (Titan : steer à fond
		/// du côté du dash pendant ≈ 1 frame de replay, ses roues avant restent au sol). 0 = steer vers
		/// la cible. 8 → 3 (5 déc. 2026, tests longs) : à 8, le braquage chevauche le contact suivant et la
		/// voiture s'écrase au lieu de rebasculer ; 697 → 802 dashes enchaînés sur 8 conditions de banc.</summary>
		public float SteerWithDashTicks = 3;
		/// <summary>Au-delà de cet écart de cap (deg), on dodge du côté de la cible (correction de cap).</summary>
		public float AltMaxErrDeg = 20;
		/// <summary>Ticks de cancel plein (stick de tangage à +1) après chaque micro-dash.</summary>
		public float ChainCancelTicks = 2;
		/// <summary>Ensuite, nez visé : stick = clamp((DashPitchDeg − nez) / ChainPitchSpanDeg, −1, 1).
		/// Pendant le flip il ne fait que doser le cancel ; roues en l'air, c'est du contrôle aérien.
		/// Titan : nez ≈ −10° pendant toute la chaîne.</summary>
		public float DashPitchDeg = -8;
		/// <summary>Écart de nez (deg) qui donne le stick plein.</summary>
		public float ChainPitchSpanDeg = 2;
		/// <summary>Powerslide tenu pendant ce nombre de ticks à partir de chaque dodge (Titan : à
		/// presque chaque dodge / contact, pas en continu ; en continu, ça casse la chaîne). Banc RocketGPU
		/// (5 déc. 2026) : 4 ticks → 53 dashes enchaînés au total, 0 → 60 ; laissé à 0 par défaut, à
		/// réessayer en jeu.</summary>
		public float HandbrakeTicks = 0;
		/// <summary>1 : powerslide aussi tant que la voiture compte « au sol » pendant la chaîne (Romain :
		/// « il fait powerslide quand il touche le sol »). Banc RocketGPU : pas mieux que sans ; 0 par
		/// défaut, à réessayer en jeu.</summary>
		public float HandbrakeOnGround = 0;
		/// <summary>Ticks au sol (atterrissage à plat) après lesquels la chaîne est cassée : on relance
		/// par l'entrée.</summary>
		public float GroundReDashTicks = 20;

		// --- Adaptatif : juste ce qu'il faut de dashes pour passer supersonique (Romain, 5 déc. 2026) ---
		/// <summary>Croisière : dès que la vitesse au sol atteint ce seuil (uu/s), plus de dash ; la voiture
		/// se pose et roule au throttle, sans boost (au sol, le throttle tient la vitesse au-dessus de 1410).
		/// Un seul dash suffit à un départ rapide : on n'en fait qu'un. 9999 = jamais (chaîne continue,
		/// comme Titan à 2300).</summary>
		public float CruiseSpeed = 2200;
		/// <summary>En croisière, pas de nouvelle entrée tant que la vitesse reste au-dessus de ce seuil
		/// (RL garde le statut supersonique jusqu'à 2100).</summary>
		public float CruiseReEntrySpeed = 2100;
		/// <summary>Powerslide pendant ce nombre de ticks à l'atterrissage du dernier dash (passage en
		/// croisière) : la voiture se pose penchée et en biais, le powerslide évite de perdre de la vitesse
		/// en frottement latéral. 0 = rien. Banc (5 déc. 2026) : 8 et 15 ticks ne changent rien, le
		/// wavedash se pose déjà à plat.</summary>
		public float LandHandbrakeTicks = 0;
		/// <summary>Wavedash simple (comme <c>Wavedash</c> de RedUtils : saut, à plat nez un peu relevé,
		/// dodge AVANT juste avant le sol, réception à plat) au lieu de l'entrée de Titan quand il suffit
		/// à atteindre <see cref="CruiseSpeed"/> : vitesse + <see cref="WaveGain"/> (+ <see cref="WaveBoostGain"/>
		/// s'il reste du boost) ≥ CruiseSpeed. Gain attendu du dodge avant (uu/s) ; 0 = jamais de wavedash.</summary>
		public float WaveGain = 450;
		/// <summary>Gain (uu/s) que le boost peut ajouter pendant le vol du wavedash. Le boost n'est tenu
		/// que tant que vitesse + <see cref="WaveGain"/> &lt; CruiseSpeed : juste ce qui manque. 0 = sans boost.</summary>
		public float WaveBoostGain = 300;
		/// <summary>Wavedash : nez visé pendant le vol (deg, + = haut).</summary>
		public float WaveNoseDeg = 10;
		/// <summary>Wavedash : hauteur (centre) sous laquelle part le dodge, en descente. Banc (5 déc.
		/// 2026) : à 40 la voiture part en front flip avant de toucher (nez −36°) ; à 30, roues posées
		/// 3 ticks après le dodge, 2286 uu/s gardés.</summary>
		public float WaveDodgeZ = 30;
		/// <summary>Wavedash : pas de dodge sous ce nez (deg) : un dodge avant nez piqué part en front flip.</summary>
		public float WaveMinNoseDeg = -10;
		/// <summary>Wavedash seulement si la cible est à moins de cet angle du nez (deg) ; sinon on tourne
		/// au sol d'abord. Le dodge part droit devant : visé vers la cible, sa composante latérale
		/// (amplifiée par la vitesse) fait poser la voiture en biais et coûte plus qu'elle ne corrige
		/// (banc, 5 déc. 2026 : A0 2164 → 2131 uu/s à l'arrivée en visant).</summary>
		public float WaveMaxAngleDeg = 5;
		/// <summary>Durée du wavedash, du saut au contact (s ; banc : ≈ 0,95). Pas de wavedash si la cible
		/// est plus près que vitesse de vol (boost compris) × durée : il se poserait après elle. On garde
		/// alors l'entrée de Titan.</summary>
		public float WaveTime = 0.95f;

		// --- Entrées continues ---
		/// <summary>Throttle pendant l'entrée et la chaîne (rejouer Titan avec throttle 0 : 4-5 dodges
		/// rendus sur 9 au lieu de 7).</summary>
		public float ChainThrottle = 1;
		/// <summary>1 : boost pendant la chaîne (Titan : non, plus de boost après l'entrée).</summary>
		public float ChainBoost = 0;
		/// <summary>1 : boost au sol (conduite, ligne de base) quand le nez est dans l'axe de la cible.</summary>
		public float UseBoost = 1;
		/// <summary>Écart max (deg) entre le nez et la cible pour booster.</summary>
		public float BoostMaxAngleDeg = 20;
		/// <summary>Gain de braquage (steer = gain × écart de cap en rad).</summary>
		public float SteerGain = 3;

		public ChainDashParams Clone() => (ChainDashParams)MemberwiseClone();
	}

	/// <summary>
	/// Contrôleur du chaindash, <b>pur</b> : il ne lit que la voiture (<see cref="Car"/>, telle que le
	/// paquet RLBot la donne) et la cible, et rend les entrées du tick. Pas de RUBot, pas de Field,
	/// pas de Game : le banc hors jeu (RocketGPU, tests/chaindashes) et le bot en jeu exécutent
	/// exactement ce code.
	///
	/// <para><b>Séquence de Titan</b> (replay 2875, vérifiée frame par frame, voir le skill
	/// /chaindash) :</para>
	/// <list type="number">
	/// <item>tout petit saut, nez qui pique et bascule du côté opposé au futur dodge, sans boost ;</item>
	/// <item>boost à l'approche du sommet, air roll + nez qui remonte en descente ;</item>
	/// <item>dodge avant-gauche à z ≈ 64 en descente, cancel plein jusqu'au contact ;</item>
	/// <item>chaîne : redash dès que la voiture quitte le sol après un contact (3 roues = dodge rendu),
	/// côté opposé à la pente ou dans le sens du roulis, cancel plein 2 ticks puis nez tenu à ≈ −11°,
	/// powerslide autour de chaque dodge, throttle à fond, sans boost.</item>
	/// </list>
	///
	/// <para><b>Seules entrées utilisées</b> : position, vitesse, orientation, <c>IsGrounded</c>
	/// (contact des roues). La vitesse de roulis est dérivée de l'orientation (pas de dépendance à la
	/// convention de la vitesse angulaire). « Dodge disponible » est déduit par le contrôleur lui-même
	/// (il sait quand il a dodgé, et voit le contact suivant).</para>
	/// </summary>
	public sealed class ChainDashController
	{
		public enum Phase { Drive, EntryJump, Air }

		private const float TickRate = 120f;
		private const float Deg = MathF.PI / 180f;

		public readonly ChainDashParams P;

		public Phase State { get; private set; } = Phase.Drive;
		/// <summary>Dodges lancés depuis la création.</summary>
		public int Dashes { get; private set; }
		/// <summary>Dodges lancés sans saut juste avant (vrais micro-dashes enchaînés).</summary>
		public int ChainedDashes { get; private set; }
		/// <summary>Sauts d'entrée lancés.</summary>
		public int Entries { get; private set; }

		private float _phaseTime;
		private float _airTime;          // depuis le dernier contact des roues
		private float _groundTime;       // depuis le début du contact courant
		private float _settleTime;       // posée et |vz| faible depuis
		private bool _lastJump;
		private bool _dashedSinceGround; // dodge consommé, pas encore rendu par un contact
		private bool _firstDash = true;  // prochain dodge = celui de l'entrée
		private bool _entryCancel;       // dodge d'entrée parti, premier contact pas encore vu
		private float _sinceEntry;       // depuis le début du saut d'entrée
		private float _sinceDodge = 999f;
		private bool _leftGround;        // décollé au moins une fois depuis l'entrée
		private int _lastSide = 0;
		private int _entrySide = -1;
		private bool _entryTrack;
		private float _prevRoll = float.NaN, _prevNose = float.NaN;
		private bool _wasGrounded = true;
		private float _liftRoll, _liftRate;
		private float _entrySpeed;
		private int _flatSide;
		private float _rollRate, _noseRate, _roll, _nose, _lead;
		private float _landHb;           // powerslide d'atterrissage restant (s)
		private bool _wave;              // entrée en cours = wavedash simple (pas la séquence de Titan)

		/// <summary>Wavedashes simples lancés (entrées adaptatives, voir <see cref="ChainDashParams.WaveGain"/>).</summary>
		public int Waves { get; private set; }

		/// <summary>Croisière : vitesse cible atteinte, plus de dash ni de boost (voir
		/// <see cref="ChainDashParams.CruiseSpeed"/>).</summary>
		public bool Cruising { get; private set; }

		public ChainDashController(ChainDashParams p)
		{
			P = p ?? new ChainDashParams();
		}

		/// <summary>Entrées du tick. <paramref name="dt"/> : temps depuis l'appel précédent.</summary>
		public Controller Step(Car car, Vec3 target, float dt)
		{
			dt = Utils.Cap(dt, 1f / 240f, 1f / 30f);
			_phaseTime += dt;
			_sinceEntry += dt;
			_sinceDodge += dt;
			if (!car.IsGrounded) _leftGround = true;

			if (car.IsGrounded)
			{
				_groundTime += dt;
				_airTime = 0f;
				_dashedSinceGround = false;
			}
			else
			{
				_groundTime = 0f;
				_airTime += dt;
			}

			// Attitude réelle. Roulis + = côté droit en bas (convention Mat3x3) ; nez + = vers le haut.
			float roll = MathF.Atan2(-car.Right.z, car.Up.z);
			float nose = MathF.Asin(Utils.Cap(car.Forward.z, -1f, 1f));
			float rollRate = 0f;
			if (!float.IsNaN(_prevRoll))
			{
				float d = roll - _prevRoll;
				if (d > MathF.PI) d -= 2f * MathF.PI;
				if (d < -MathF.PI) d += 2f * MathF.PI;
				rollRate = d / dt;
			}
			_prevRoll = roll;
			_noseRate = float.IsNaN(_prevNose) ? 0f : (nose - _prevNose) / dt;
			_prevNose = nose;
			// Compensation de latence : on décide sur l'état extrapolé au moment où l'entrée s'appliquera.
			_lead = P.LatencyTicks / TickRate;
			roll += rollRate * _lead;
			nose += _noseRate * _lead;
			_rollRate = rollRate;
			_roll = roll; _nose = nose;
			if (!car.IsGrounded && _wasGrounded) { _liftRoll = roll; _liftRate = rollRate; _flatSide = 0; }
			_wasGrounded = car.IsGrounded;

			Vec3 toTarget = (target - car.Location).Flatten();
			float dist = toTarget.Length();
			Vec3 fwd = car.Forward.FlatNorm();
			if (fwd.Length() < 0.5f) fwd = car.Velocity.FlatNorm();
			Vec3 dir = dist > 1f ? toTarget / dist : fwd;
			Vec3 rightFlat = new Vec3(-fwd.y, fwd.x, 0f);
			// > 0 : cible à droite.
			float err = MathF.Atan2(dir.Dot(rightFlat), dir.Dot(fwd));
			float speed = car.Velocity.FlatLen();
			// Croisière (adaptatif) : vitesse cible atteinte -> plus de dash ; on n'en sort que si la
			// vitesse retombe nettement. Seulement au sol (conduite) ou après un wavedash simple, qui se
			// pose à plat : une chaîne de Titan arrêtée en plein balancement se pose penchée, rebondit et
			// perd le supersonique (banc, 5 déc. 2026 : arrivées ≥ 2200 sur les tests longs 25 → 11) ;
			// elle continue donc tant qu'elle tient, comme Titan à 2300.
			if (P.Enabled >= 0.5f)
			{
				bool flat = State == Phase.Drive || (_wave && !_firstDash);
				if (speed >= P.CruiseSpeed && flat) Cruising = true;
				else if (speed < P.CruiseReEntrySpeed) Cruising = false;
			}
			bool stop = P.Enabled < 0.5f || speed >= P.StopSpeed || dist < P.MinDistance || Cruising;

			var c = new Controller();

			switch (State)
			{
				case Phase.Drive:
				{
					GroundDrive(car, err, speed, ref c);
					if (_landHb > 0f)
					{
						// Atterrissage du dernier dash : powerslide (garde la vitesse en se posant de biais).
						c.Handbrake = true;
						_landHb -= dt;
					}
					if (!car.IsGrounded)
					{
						// En l'air sans chaîne (départ en vol, rebond) : atterrir à plat, dans l'axe.
						Attitude(car, dir, 0f, 0f, ref c);
						break;
					}
					bool upright = car.Up.z > 0.95f;
					if (car.IsGrounded && MathF.Abs(car.Velocity.z) < P.EntrySettleVz) _settleTime += dt; else _settleTime = 0f;
					bool settled = _groundTime >= 1.5f / TickRate && _settleTime >= Ticks(P.EntrySettleTicks);
					// Adaptatif : un seul wavedash suffit-il à passer en croisière ?
					float boostGain = P.UseBoost >= 0.5f && car.Boost > 0 ? P.WaveBoostGain : 0f;
					// Vitesse pendant le vol : le boost tenu jusqu'à ce que vitesse + gain du dodge suffise.
					float flight = speed + Utils.Cap(P.CruiseSpeed - P.WaveGain - speed, 0f, boostGain);
					bool wave = P.WaveGain > 0f && speed + P.WaveGain + boostGain >= P.CruiseSpeed
						&& dist >= flight * P.WaveTime;
					float maxAngle = wave ? P.WaveMaxAngleDeg : P.StartMaxAngleDeg;
					if (!stop && speed < P.EntryMaxSpeed && upright && settled && MathF.Abs(err) < maxAngle * Deg && !_lastJump)
					{
						Enter(Phase.EntryJump);
						_firstDash = true;
						_entryCancel = false;
						_sinceEntry = 0f;
						_leftGround = false;
						_entrySide = MathF.Abs(err) <= P.AltMaxErrDeg * Deg
							? (P.EntrySide < 0f ? -1 : 1)
							: (err >= 0f ? 1 : -1);
						_entryTrack = P.EntryTrack >= 0.5f && speed < P.EntryTrackMaxSpeed;
						_entrySpeed = speed;
						_wave = wave;
						if (_wave) Waves++;
						Entries++;
						c.Jump = true;
						c.Boost = false;
						c.Throttle = P.ChainThrottle;
					}
					break;
				}

				case Phase.EntryJump:
				{
					// Tout petit saut, sans boost.
					c.Jump = _phaseTime < Ticks(P.EntryJumpTicks);
					c.Throttle = P.ChainThrottle;
					c.Steer = Utils.Cap(err * P.SteerGain, -1f, 1f);
					if (_wave) Attitude(car, dir, P.WaveNoseDeg * Deg, 0f, ref c);
					else EntryAttitude(car, dir, ref c);
					if (!c.Jump)
						Enter(Phase.Air);
					break;
				}

				case Phase.Air:
				{
					c.Throttle = P.ChainThrottle;
					c.Steer = Utils.Cap(err * P.SteerGain, -1f, 1f);

					if (_firstDash && _wave)
					{
						// Wavedash simple : à plat, nez un peu relevé, boost seulement s'il manque de la
						// vitesse, dodge avant juste avant le sol.
						Attitude(car, dir, P.WaveNoseDeg * Deg, 0f, ref c);
						c.Boost = P.UseBoost >= 0.5f && speed + P.WaveGain < P.CruiseSpeed && speed < 2290f;
						bool canDodge = !car.IsGrounded && !_dashedSinceGround && !_lastJump;
						bool trigger = car.Velocity.z < 0f && car.Location.z <= P.WaveDodgeZ && nose >= P.WaveMinNoseDeg * Deg;
						if (canDodge && trigger)
							Dodge(0, 0f, ref c);
						else if (_leftGround && car.IsGrounded)
							Enter(Phase.Drive); // reposé sans dodge (nez trop piqué) : à plat, on rend la main
						break;
					}

					if (_firstDash)
					{
						// Entrée : attitude de Titan, boost à l'approche du sommet seulement.
						EntryAttitude(car, dir, ref c);
						// Titan : ni throttle ni boost à la montée, les deux à l'approche du sommet.
						bool push = car.Velocity.z < P.EntryBoostVz || _entrySpeed >= P.EntryPushSpeed;
						c.Boost = P.UseBoost >= 0.5f && push && speed < 2290f;
						c.Throttle = push ? P.ChainThrottle : 0f;
						bool canDodge = !car.IsGrounded && !_dashedSinceGround && !_lastJump;
						bool trigger = _entryTrack
							? _sinceEntry >= Ticks(P.EntryDodgeTicks) && car.Velocity.z < 0f && car.Location.z <= P.EntryDodgeZ
							: _sinceEntry >= Ticks(P.EntryFixedDodgeTicks)
								&& (P.EntryWaitFall < 0.5f || (car.Velocity.z < 0f && car.Location.z <= P.EntryFixedDodgeZ));
						if (canDodge && trigger)
							Dodge(_entrySide, P.DodgeAngleDeg, ref c);
						else if (_leftGround && car.IsGrounded && _groundTime >= Ticks(P.GroundReDashTicks))
							Enter(Phase.Drive); // retombé sans dodger
						break;
					}

					c.Boost = P.ChainBoost >= 0.5f && speed < 2290f;

					if (stop)
					{
						Attitude(car, dir, 0f, 0f, ref c);
						if (car.IsGrounded)
						{
							if (Cruising && P.LandHandbrakeTicks > 0f)
							{
								_landHb = P.LandHandbrakeTicks / TickRate;
								c.Handbrake = true;
							}
							Enter(Phase.Drive);
						}
						break;
					}

					// Atterri à plat et resté au sol : la chaîne est cassée, on relance par l'entrée.
					if (car.IsGrounded && _groundTime >= Ticks(P.GroundReDashTicks))
					{
						Enter(Phase.Drive);
						break;
					}

					// Redash dès que la voiture quitte le sol après le contact qui a rendu le dodge.
					bool canRedash = !car.IsGrounded && !_dashedSinceGround && !_lastJump && !_entryCancel
						&& _airTime >= Ticks(P.ReDashDelayTicks);
					if (canRedash)
					{
						float angle = speed >= P.SupersonicDashSpeed ? P.DodgeAngleSupersonicDeg
							: speed >= P.FastSpeed ? P.DodgeAngleFastDeg : P.DodgeAngleDeg;
						bool flat = MathF.Abs(_liftRoll) < P.FlatAngleTiltDeg * Deg && MathF.Abs(_liftRate) < P.FlatAngleMaxRateDps * Deg;
						if (!flat)
						{
							Dodge(ChainSide(err, roll, rollRate), angle, ref c);
							break;
						}
						if (P.FlatDiagonal < 0.5f)
						{
							Dodge(ChainSide(err, roll, rollRate), MathF.Max(angle, P.DodgeAngleFlatDeg), ref c);
							break;
						}
						// À plat : côté choisi au décollage, puis attendre bascule + nez remonté (Titan).
						if (_flatSide == 0) _flatSide = ChainSide(err, _liftRoll, _liftRate);
						if (roll * _flatSide >= P.FlatDashMinRollDeg * Deg && nose >= P.FlatDashMinNoseDeg * Deg)
						{
							Dodge(_flatSide, angle, ref c);
							break;
						}
						if (_airTime >= Ticks(P.FlatWaitTicks))
						{
							Dodge(_flatSide, MathF.Max(angle, P.DodgeAngleFlatDeg), ref c);
							break;
						}
					}

					if (_sinceDodge < (P.SteerWithDashTicks + 0.5f) / TickRate)
						c.Steer = _lastSide;

					// Entre deux dashes : cancel plein juste après le dodge, puis nez tenu.
					if (_entryCancel || _sinceDodge < (P.ChainCancelTicks + 0.5f) / TickRate)
						c.Pitch = _entryCancel ? P.EntryCancel : 1f;
					else
						c.Pitch = Utils.Cap((P.DashPitchDeg * Deg - nose) / (MathF.Max(P.ChainPitchSpanDeg, 0.1f) * Deg), -1f, 1f);
					c.Yaw = 0f;
					c.Roll = 0f;
					break;
				}
			}

			// Après le dodge d'entrée, jusqu'au premier contact : cancel du tangage.
			if (_entryCancel)
			{
				if (car.IsGrounded)
					_entryCancel = false;
				else if (!c.Jump)
				{
					c.Pitch = _wave ? 0f : P.EntryCancel; // wavedash : dodge au ras du sol, pas de cancel
					c.Yaw = 0f;
					c.Roll = 0f;
				}
			}

			// Powerslide autour de chaque dodge (le tick du dodge compris).
			if (State == Phase.Air && _sinceDodge < (P.HandbrakeTicks + 0.5f) / TickRate)
				c.Handbrake = true;
			if (State == Phase.Air && !_firstDash && P.HandbrakeOnGround >= 0.5f && car.IsGrounded)
				c.Handbrake = true;

			_lastJump = c.Jump;
			return c;
		}

		/// <summary>Courbe d'entrée de Titan (replay 2875), une valeur par frame à 30 Hz depuis le début
		/// du saut, jusqu'au dodge (0,633 s) : nez (deg, + = haut).</summary>
		public static readonly float[] TitanEntryPitch =
		{
			-0.5f, -0.5f, -0.5f, -0.8f, -1.9f, -3.9f, -6.8f, -10.4f, -13.9f, -16.7f,
			-19.1f, -21.0f, -21.9f, -22.1f, -21.5f, -20.3f, -18.6f, -16.3f, -13.2f, -9.9f,
		};
		/// <summary>Même courbe : roulis (deg, + = côté droit en bas), pour un dodge d'entrée à gauche.</summary>
		public static readonly float[] TitanEntryRoll =
		{
			0f, 0f, 0f, 0.9f, 3.9f, 8.8f, 14.1f, 17.0f, 18.8f, 19.3f,
			18.0f, 16.3f, 16.2f, 17.3f, 19.3f, 22.1f, 25.6f, 28.8f, 31.0f, 31.3f,
		};

		private static float Curve(float[] c, float t)
		{
			float x = Utils.Cap(t * 30f, 0f, c.Length - 1);
			int i = System.Math.Min((int)x, c.Length - 2);
			float f = x - i;
			return c[i] + (c[i + 1] - c[i]) * f;
		}

		/// <summary>Attitude d'entrée : montée = nez piqué + bascule ; descente = air roll + nez qui
		/// remonte. La bascule est toujours du côté OPPOSÉ au dodge d'entrée.</summary>
		private void EntryAttitude(Car car, Vec3 dir, ref Controller c)
		{
			if (_entryTrack)
			{
				// Suivi de la courbe de Titan : consigne et vitesse de consigne (dérivée de la courbe).
				const float h = 1f / 60f;
				float t = _sinceEntry, mirror = -_entrySide; // courbe relevée pour un dodge à gauche
				float tp = Curve(TitanEntryPitch, t) * Deg;
				float tr = mirror * Curve(TitanEntryRoll, t) * Deg;
				float tpRate = (Curve(TitanEntryPitch, t + h) - Curve(TitanEntryPitch, t - h)) / (2f * h) * Deg;
				float trRate = mirror * (Curve(TitanEntryRoll, t + h) - Curve(TitanEntryRoll, t - h)) / (2f * h) * Deg;
				Attitude(car, dir, tp, tr, ref c); // lacet
				float sp = MathF.Max(P.EntryTrackSpanDeg, 0.5f) * Deg;
				c.Pitch = Utils.Cap((tp - _nose + (tpRate - _noseRate) * P.EntryTrackKd) / sp, -1f, 1f);
				c.Roll = Utils.Cap((tr - _roll + (trRate - _rollRate) * P.EntryTrackKd) / sp, -1f, 1f);
				return;
			}
			bool up = car.Velocity.z > 0f;
			float pitch = (up ? P.EntryUpPitchDeg : P.EntryPitchDeg) * Deg;
			float roll = -_entrySide * (up ? P.EntryUpRollDeg : P.EntryRollDeg) * Deg;
			Attitude(car, dir, pitch, roll, ref c); // lacet
			float span = MathF.Max(P.EntryAttSpanDeg, 0.5f) * Deg;
			c.Pitch = Utils.Cap((pitch - _nose - _noseRate * P.EntryAttKd) / span, -1f, 1f);
			c.Roll = Utils.Cap((roll - _roll - _rollRate * P.EntryAttKd) / span, -1f, 1f);
		}

		private void Dodge(int side, float angleDeg, ref Controller c)
		{
			float a = angleDeg * Deg;
			c.Pitch = -MathF.Cos(a);
			c.Yaw = side * MathF.Sin(a);
			c.Roll = 0f;
			c.Jump = true;

			if (_firstDash)
				_entryCancel = true;
			else
				ChainedDashes++;
			Dashes++;
			_dashedSinceGround = true;
			_firstDash = false;
			_lastSide = side;
			_sinceDodge = 0f;
		}

		/// <summary>
		/// Côté du micro-dash (+1 droite, −1 gauche), comme Titan : penchée nettement, côté opposé à la
		/// pente (l'arrière du côté bas vient de toucher) ; à peu près à plat mais en train de rouler,
		/// dans le sens du roulis (on amplifie le balancement) ; sinon on alterne. Un gros écart de cap
		/// prime : dodge du côté de la cible.
		/// </summary>
		private int ChainSide(float err, float roll, float rollRate)
		{
			if (MathF.Abs(err) > P.AltMaxErrDeg * Deg)
				return err >= 0f ? 1 : -1;
			if (MathF.Abs(roll) >= P.SideTiltDeg * Deg)
				return roll > 0f ? -1 : 1;
			if (MathF.Abs(rollRate) >= P.SideRateDps * Deg)
				return (rollRate > 0f ? 1 : -1) * (P.FlatCounterRoll >= 0.5f ? -1 : 1);
			return _lastSide == 0 ? -1 : -_lastSide;
		}

		private void GroundDrive(Car car, float err, float speed, ref Controller c)
		{
			c.Steer = Utils.Cap(err * P.SteerGain, -1f, 1f);
			c.Throttle = 1f;
			// En croisière, le throttle tient la vitesse : pas de boost (Cruising reste faux à Enabled = 0).
			c.Boost = P.UseBoost >= 0.5f && MathF.Abs(err) < P.BoostMaxAngleDeg * Deg && speed < 2290f && !Cruising;
		}

		/// <summary>
		/// Oriente la voiture : cap vers <paramref name="dir"/>, assiette <paramref name="pitch"/>,
		/// roulis <paramref name="roll"/> (rad, + = toit vers la droite). Même boucle PD et mêmes gains
		/// que <c>RUBot.AimAt</c> (Tools.cs) et <c>ShotReference.AimAt</c>, dont les signes sont
		/// éprouvés.
		/// </summary>
		private static void Attitude(Car car, Vec3 dir, float pitch, float roll, ref Controller c)
		{
			float yaw = MathF.Atan2(dir.y, dir.x);
			Mat3x3 wanted = new Mat3x3(new Vec3(pitch, yaw, roll));

			Vec3 localTarget = car.Local(wanted.Forward);
			Vec3 localUp = car.Local(wanted.Up);
			Vec3 localAngVel = car.Local(car.AngularVelocity);

			float pitchAngle = MathF.Atan2(localTarget.z, localTarget.x);
			float yawAngle = MathF.Atan2(localTarget.y, localTarget.x);
			float rollAngle = MathF.Atan2(localUp.y, localUp.z);

			c.Pitch = SteerPD(pitchAngle, localAngVel.y * 0.2f);
			c.Yaw = SteerPD(yawAngle, -localAngVel.z * 0.15f);
			c.Roll = SteerPD(rollAngle, localAngVel.x * 0.25f);
		}

		private static float SteerPD(float angle, float rate) =>
			Utils.Cap(MathF.Pow(35 * (angle + rate), 3) / 10, -1f, 1f);

		private void Enter(Phase phase)
		{
			State = phase;
			_phaseTime = 0f;
		}

		private static float Ticks(float ticks) => (ticks - 0.5f) / TickRate;
	}

	/// <summary>
	/// Action RedUtils : va vers <see cref="Target"/> en chaindash. Utilisable par n'importe quel bot :
	/// <code>
	/// Action = new ChainDash(cible);              // réglages par défaut
	/// Action = new ChainDash(cible, mesReglages); // ou ses propres ChainDashParams
	/// </code>
	/// <para><b>Adaptative</b> selon la vitesse au moment de partir, pour passer supersonique avec le
	/// moins de boost possible :</para>
	/// <list type="bullet">
	/// <item>déjà à <see cref="ChainDashParams.CruiseSpeed"/> (2200) : throttle seul, ni dash ni boost ;</item>
	/// <item>un wavedash suffit : un seul wavedash avant, à plat, juste le boost qui manque, puis
	/// croisière ;</item>
	/// <item>sinon : l'entrée de Titan puis la chaîne de micro-dashes sur les roues avant.</item>
	/// </list>
	/// <para>Ne se termine pas d'elle-même (comme <c>Drive</c>) : l'appelant la remplace quand la cible
	/// change ou qu'il veut faire autre chose. Interruptible seulement au sol.
	/// <see cref="Controller"/> expose l'état (phase, nombre de dashes, croisière).</para>
	/// </summary>
	public sealed class ChainDash : IAction
	{
		public bool Finished => false;
		public bool Interruptible => _ctl.State == ChainDashController.Phase.Drive;

		public Vec3 Target;
		public ChainDashController Controller => _ctl;

		private readonly ChainDashController _ctl;
		private float _lastTime = -1f;

		public ChainDash(Vec3 target, ChainDashParams p = null)
		{
			Target = target;
			_ctl = new ChainDashController(p ?? new ChainDashParams());
		}

		public void Run(RUBot bot)
		{
			float now = Game.Time;
			float dt = _lastTime < 0f || now <= _lastTime ? 1f / 120f : now - _lastTime;
			_lastTime = now;
			bot.Controller = _ctl.Step(bot.Me, Target, dt);
		}
	}
}
