using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Plus.HabboHotel.Users.Grants;
using Plus.Plugins;

namespace Plus.Communication.RCON.Commands.Hotel;

/// <summary>The answer to a JSON request holds the lines that the console would show. An operation answers with its status as an object.</summary>
internal class PluginsCommand(IPluginService plugins, ILogger<PluginsCommand> logger, IOptions<RconConfiguration>? rcon = null) : IAcknowledgedRconCommand
{
    private const string BrokeOff = "The command failed in the emulator. The log has the error.";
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

        try {
            return await RunAsync(parameters, operation);
        }
        catch (Exception e) {
            logger.LogError(e, "The command [{Command}] failed", NameOf(parameters));

            return new(GrantOutcome.InternalError, operation ? new { id = IdOf(parameters), reason = BrokeOff, reasonCode = PluginReason.Word(ReasonCode.EmulatorError) } : null, BrokeOff);
        }
    }

    private async Task<GrantOutcome> RunAsync(string[] parameters, bool operation)
    {
        var lines = await plugins.RunCommandAsync(parameters, staff: false);

        // Plus Manager asks for the status again and again, so only the lines for people go to the log.
        if (!operation) {
            var level = parameters is ["list" or "info", ..] ? LogLevel.Debug : LogLevel.Information;

            foreach (var line in lines) {
                logger.Log(level, "{Line}", line);
            }
        }

        return lines is [PluginConsole.Usage] ? GrantOutcome.Fail(GrantOutcome.InvalidPayload, PluginConsole.Usage)
            : operation ? GrantOutcome.Success(JsonSerializer.Deserialize<JsonElement>(lines[0]))
            : GrantOutcome.Success(lines);
    }

    /// <summary>The command for the log. The words after the name of a purge command can hold the code that lets it run, and that code goes in no log.</summary>
    private static string NameOf(string[] words) => string.Join(' ', (words is ["purge", ..] ? words.Take(3) : words).Prepend("plugins"));

    /// <summary>The plugin that an operation is about. A cancel names only the operation.</summary>
    private static string IdOf(string[] words) => words is [not "cancel", var id, ..] ? id : "";
}
