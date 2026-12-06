using System;
using System.Globalization;
using RedUtils;
using RedUtils.Math;
using RLGameState = RLBotDotNet.GameState.GameState;

namespace ChainDash
{
	/// <summary>
	/// Bot à fonction unique : on lui donne une position (<see cref="Target"/>), il roule jusqu'à elle.
	///
	/// <para>Deux façons de conduire :</para>
	/// <list type="bullet">
	/// <item><b>Drive</b> (défaut) : la conduite de RedUtils, avec ses dodges, speedflips et
	/// wavedashes automatiques. C'est la référence « ce que sait faire notre bot aujourd'hui ».</item>
	/// <item><b>ChainDash</b> (argument <c>--chaindash</c>) : l'action <see cref="RedUtils.ChainDash"/>,
	/// avec les réglages de <c>tests/chaindashes/ChainDash/params.json</c> s'il existe, sinon les
	/// défauts du code (<see cref="ParamsIO.LoadDefault"/>).</item>
	/// </list>
	///
	/// <para>Le pilotage des cas de test (state setting, chrono, journal) est dans
	/// <see cref="ScenarioRunner"/>. Sans fichier de scénarios, le bot reste immobile.</para>
	/// </summary>
	public class GoToBot : RUBot
	{
		/// <summary>Mode de conduite, fixé par Program depuis la ligne de commande.</summary>
		public static bool UseChainDash = false;

		/// <summary>Position à atteindre. Null : throttle neutre, la voiture roule sur son élan.</summary>
		public Vec3? Target;

		/// <summary>Sans cible : throttle à fond au lieu du neutre (attente d'un départ lancé, la voiture
		/// garde sa vitesse au lieu de ralentir en roue libre).</summary>
		public bool HoldThrottle;

		/// <summary>
		/// Autorise le boost. Drive ne booste JAMAIS avec wasteBoost=false : sans ce drapeau, la
		/// comparaison avec Titan (qui dispose du même boost au départ) serait faussée.
		/// </summary>
		public bool UseBoost = ScenarioRunner.UseBoost;

		/// <summary>Dodges du ChainDash en cours (0 en mode Drive).</summary>
		public int ChainDashes => Action is RedUtils.ChainDash cd ? cd.Controller.Dashes : 0;

		private readonly ScenarioRunner _runner;
		private ChainDashParams _params;

		public GoToBot(string botName, int botTeam, int botIndex) : base(botName, botTeam, botIndex)
		{
			_runner = new ScenarioRunner(this);
		}

		public override void Run()
		{
			// Le runner fixe Target (et place la voiture par state setting) avant de conduire.
			_runner.Tick();

			if (Target == null)
			{
				Action = null;
				if (HoldThrottle)
					Controller.Throttle = 1f;
				return;
			}

			Vec3 target = Target.Value;
			if (UseChainDash)
			{
				_params ??= ParamsIO.LoadDefault();
				if (!(Action is RedUtils.ChainDash cd) || cd.Target.Dist(target) > 1f)
					Action = new RedUtils.ChainDash(target, _params);
			}
			else if (!(Action is Drive drive) || drive.Target.Dist(target) > 1f)
			{
				Action = new Drive(Me, target, Car.MaxSpeed, allowDodges: true, wasteBoost: UseBoost);
			}
		}

		/// <summary>Trace tick par tick du ChainDash en cours : une ligne CSV par tick, colonnes
		/// <see cref="TraceHeader"/> (mêmes noms que la trace du banc, plus <c>dt</c>). Null : rien.</summary>
		public static Action<string> TraceSink;

		public const string TraceHeader =
			"tick,t,phase,x,y,z,speed,vz,pitch_deg,roll_deg,grounded,has_jumped,has_flipped,is_flipping,"
			+ "progress,lateral,in_throttle,in_steer,in_pitch,in_yaw,in_roll,in_jump,in_boost,dashes,chained,in_hb,dt";

		private int _traceTick;
		private float _traceLastTime = -1f;

		/// <summary>Après l'action : les entrées du tick sont dans <c>Controller</c>, on les trace.</summary>
		protected override void AfterAction()
		{
			if (TraceSink == null || !(Action is RedUtils.ChainDash cd))
				return;
			float now = Game.Time;
			float dt = _traceLastTime < 0f || now <= _traceLastTime ? 1f / 120f : now - _traceLastTime;
			_traceLastTime = now;
			Car car = Me;
			var c = Controller;
			static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
			float pitch = MathF.Asin(Utils.Cap(car.Forward.z, -1f, 1f)) * 180f / MathF.PI;
			float roll = MathF.Atan2(-car.Right.z, car.Up.z) * 180f / MathF.PI;
			// has_flipped : HasDoubleJumped du paquet (RLBot ne donne pas « dodge utilisé ») ; is_flipping inconnu.
			TraceSink(string.Join(",",
				_traceTick++, F(now), cd.Controller.State, F(car.Location.x), F(car.Location.y), F(car.Location.z),
				F(car.Velocity.FlatLen()), F(car.Velocity.z), F(pitch), F(roll),
				car.IsGrounded ? 1 : 0, car.HasJumped ? 1 : 0, car.HasDoubleJumped ? 1 : 0, "",
				"", "",
				F(c.Throttle), F(c.Steer), F(c.Pitch), F(c.Yaw), F(c.Roll), c.Jump ? 1 : 0, c.Boost ? 1 : 0,
				cd.Controller.Dashes, cd.Controller.ChainedDashes, c.Handbrake ? 1 : 0, F(dt)));
		}

		/// <summary>SetGameState est protégé dans RLBotDotNet.Bot : on l'expose au runner.</summary>
		internal void ApplyGameState(RLGameState state) => SetGameState(state);
	}
}
