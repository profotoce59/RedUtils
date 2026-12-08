from rlbot.agents.base_agent import BOT_CONFIG_AGENT_HEADER
from rlbot.agents.executable_with_socket_agent import ExecutableWithSocketAgent
from rlbot.parsing.custom_config import ConfigHeader, ConfigObject

# This file is kinda like the middle-man between your bot and RLBot
# It provides the port to RLBot on which your bot is connected,
# and loads the executable linked in the config to RLBot!

DEFAULT_PORT = 36969


class DotNetBot(ExecutableWithSocketAgent):
    # Port du serveur C# (Bot.exe le recoit en argument). Il est lu dans Bot.cfg ([Bot Parameters] port) :
    # deux versions du bot lancees ensemble dans RLBot DOIVENT avoir des ports differents. Avec le meme
    # port, le second Bot.exe ne peut pas ouvrir le socket et tous les agents se connectent au premier :
    # toutes les voitures jouent alors le meme code.
    port = DEFAULT_PORT

    def get_port(self) -> int:
        return self.port

    def load_config(self, config_header: ConfigHeader):
        # Grabs the executable in the config
        self.executable_path = config_header.getpath('executable_path')
        self.logger.info("Executable is configured as {}".format(self.executable_path))
        try:
            self.port = int(config_header.get('port'))
        except (TypeError, ValueError):
            self.port = DEFAULT_PORT
        self.logger.info("Port is configured as {}".format(self.port))

    @staticmethod
    def create_agent_configurations(config: ConfigObject):
        params = config.get_header(BOT_CONFIG_AGENT_HEADER)
        params.add_value('executable_path', str, default=None, description='Relative path to the bot executable.')
        params.add_value('port', int, default=DEFAULT_PORT,
                         description='Port of the C# bot server. Must be unique per bot version running at the same time.')
