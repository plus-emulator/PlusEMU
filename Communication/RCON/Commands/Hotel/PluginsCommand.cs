using Microsoft.Extensions.Logging;
using Plus.Plugins;

namespace Plus.Communication.RCON.Commands.Hotel;

internal class PluginsCommand(IPluginService plugins, ILogger<PluginsCommand> logger) : IRconCommand
{
    public string Description => "This command is used to list, switch on, switch off, reload and restart plugins.";

    public string Key => "plugins";
    public string Parameters => "%action% %id%";

    public async Task<bool> TryExecute(string[] parameters)
    {
        var lines = await plugins.RunCommandAsync(parameters, staff: false);

        foreach (var line in lines) {
            logger.LogInformation("{Line}", line);
        }

        return lines is not [PluginConsole.Usage];
    }
}
