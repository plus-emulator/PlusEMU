using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Plus.HabboHotel.Users.Grants;
using Plus.Plugins;

namespace Plus.Communication.RCON.Commands.Hotel;

/// <summary>The answer to a JSON request holds the lines that the console would show.</summary>
internal class PluginsCommand(IPluginService plugins, ILogger<PluginsCommand> logger, IOptions<RconConfiguration>? rcon = null) : IAcknowledgedRconCommand
{
    public string Description => "This command is used to list, switch on, switch off, reload and restart plugins.";

    public string Key => "plugins";
    public string Parameters => "%action% %id%";

    public async Task<GrantOutcome> Execute(string[] parameters)
    {
        var lines = await plugins.RunCommandAsync(parameters, staff: false);

        foreach (var line in lines) {
            logger.LogInformation("{Line}", line);
        }

        return lines is [PluginConsole.Usage] ? GrantOutcome.Fail(GrantOutcome.InvalidPayload, PluginConsole.Usage) : GrantOutcome.Success(lines);
    }
}
