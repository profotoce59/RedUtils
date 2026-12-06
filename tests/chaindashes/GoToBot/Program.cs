using System;
using System.Linq;

namespace ChainDash
{
    class Program
    {
        /// <summary>
        /// GoToBot.exe &lt;port&gt; [--chaindash] [--long | --moving | --manual]
        /// <para><c>--manual</c> : aucun state setting dans GoToBot, les départs viennent de
        /// state_setting_chaindash.py (écrits à la main).</para>
        /// <para>Sans option : conduite Drive de RedUtils (référence). Avec <c>--chaindash</c> : l'action
        /// ChainDash et les réglages de tests/chaindashes/ChainDash/params.json (défauts du code s'il manque). RLBot ne passe que le port : pour le mode
        /// chaindash, lancer l'exe depuis VS Code (« GoToBot : ChainDash »).</para>
        /// </summary>
        static void Main(string[] args)
        {
            if (args.Length == 0 || !int.TryParse(args[0], out int port))
            {
                Console.WriteLine("GoToBot : port attendu en premier argument (36970, voir goto_run_file.py).");
                return;
            }

            GoToBot.UseChainDash = args.Skip(1).Any(a => a.Equals("--chaindash", StringComparison.OrdinalIgnoreCase));
            if (args.Skip(1).Any(a => a.Equals("--long", StringComparison.OrdinalIgnoreCase)))
                ScenarioRunner.ScenarioFile = "scenarios_long.json";
            if (args.Skip(1).Any(a => a.Equals("--moving", StringComparison.OrdinalIgnoreCase)))
                ScenarioRunner.ScenarioFile = "scenarios_moving.json";
            ScenarioRunner.Manual = args.Skip(1).Any(a => a.Equals("--manual", StringComparison.OrdinalIgnoreCase));
            Console.WriteLine($"[GOTO] mode : {(GoToBot.UseChainDash ? "ChainDash (params.json ou défauts du code)" : "Drive")}, scénarios : "
                + (ScenarioRunner.Manual ? "manuels (state_setting_chaindash.py)" : ScenarioRunner.ScenarioFile));

            var botManager = new RLBotDotNet.BotManager<GoToBot>(0);
            botManager.Start(port);
        }
    }
}
