from rlbot.agents.base_agent import BOT_CONFIG_AGENT_HEADER
from rlbot.agents.executable_with_socket_agent import ExecutableWithSocketAgent
from rlbot.parsing.custom_config import ConfigHeader, ConfigObject

# Pont RLBot -> GoToBot.exe. Meme principe que ../python_run_file.py, sur un AUTRE port (36970)
# pour pouvoir lancer GoToBot sans entrer en conflit avec RedBot (36969).


class GoToBotAgent(ExecutableWithSocketAgent):
    def get_port(self) -> int:
        return 36970

    def load_config(self, config_header: ConfigHeader):
        self.executable_path = config_header.getpath('executable_path')
        self.logger.info("Executable is configured as {}".format(self.executable_path))

    @staticmethod
    def create_agent_configurations(config: ConfigObject):
        params = config.get_header(BOT_CONFIG_AGENT_HEADER)
        params.add_value('executable_path', str, default=None, description='Relative path to the bot executable.')
