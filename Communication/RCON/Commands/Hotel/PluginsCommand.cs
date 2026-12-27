using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Plus.HabboHotel.Users.Grants;
using Plus.Plugins;

namespace Plus.Communication.RCON.Commands.Hotel;

/// <summary>The answer to a JSON request holds the lines that the console would show. An operation answers with its status as an object.</summary>
internal class PluginsCommand(IPluginService plugins, ILogger<PluginsCommand> logger, IOptions<RconConfiguration>? rcon = null) : IAcknowledgedRconCommand
{
    private const string NeedsSecret = "This command needs Rcon:Secret in the configuration of the emulator.";

    public string Description => "This command is used to list, switch on, switch off, reload and restart plugins.";

    public string Key => "plugins";
    public string Parameters => "%action% %id%";

    public async Task<GrantOutcome> Execute(string[] parameters)
    {
        var operation = PluginConsole.IsOperation(parameters);

        if (operation && string.IsNullOrEmpty(rcon?.Value.Secret)) {
            return GrantOutcome.Fail(GrantOutcome.SecretRequired, NeedsSecret);
        }

        var lines = await plugins.RunCommandAsync(parameters, staff: false);

        // Plus Manager asks for the status again and again, so only the lines for people go to the log.
        if (!operation) {
            foreach (var line in lines) {
                logger.LogInformation("{Line}", line);
            }
        }

        return lines is [PluginConsole.Usage] ? GrantOutcome.Fail(GrantOutcome.InvalidPayload, PluginConsole.Usage)
            : operation ? GrantOutcome.Success(JsonSerializer.Deserialize<JsonElement>(lines[0]))
            : GrantOutcome.Success(lines);
    }
}
