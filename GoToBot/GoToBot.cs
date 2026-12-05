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
	/// avec les réglages de <c>ChainDash/params.json</c>, ceux que le banc hors jeu
	/// (ChainDashBench) a retenus.</item>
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
				_params ??= ChainDashParams.LoadDefault();
				if (!(Action is RedUtils.ChainDash cd) || cd.Target.Dist(target) > 1f)
					Action = new RedUtils.ChainDash(target, _params);
			}
			else if (!(Action is Drive drive) || drive.Target.Dist(target) > 1f)
			{
				Action = new Drive(Me, target, Car.MaxSpeed, allowDodges: true, wasteBoost: UseBoost);
			}
		}

		/// <summary>SetGameState est protégé dans RLBotDotNet.Bot : on l'expose au runner.</summary>
		internal void ApplyGameState(RLGameState state) => SetGameState(state);
	}
}
