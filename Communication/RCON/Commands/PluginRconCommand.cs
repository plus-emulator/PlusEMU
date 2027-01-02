using Plus.HabboHotel.Users.Grants;
using Plus.Plugins;
using Plus.Utilities.DependencyInjection;

namespace Plus.Communication.RCON.Commands;

/// <summary>An RCON command that a plugin offers. The answer of the plugin is the result of the request.</summary>
[NotInjected]
internal sealed class PluginRconCommand(IPluginService plugins, string key) : IAcknowledgedRconCommand
{
    public string Key => key;
    public string Parameters => string.Empty;
    public string Description => "A command of a plugin.";

    public async Task<GrantOutcome> Execute(string[] parameters) => await plugins.RunRconAsync(key, parameters) switch
    {
        { Ok: true } answer => GrantOutcome.Success(answer.Text),
        { Busy: true } answer => GrantOutcome.Fail(GrantOutcome.Busy, answer.Text),
        { } answer => GrantOutcome.Fail(GrantOutcome.InternalError, answer.Text),
        null => GrantOutcome.Fail(GrantOutcome.Busy, "The plugin is not running."),
    };
}
