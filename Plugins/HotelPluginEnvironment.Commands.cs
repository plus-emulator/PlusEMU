using Plus.Plugin.Protocol;

namespace Plus.Plugins;

internal sealed partial class HotelPluginEnvironment
{
    public IReadOnlyList<CommandRow> CommandsOf(int playerId)
    {
        if (_clients.GetClientByUserId(playerId) is not { } client || client.GetHabbo() == null) {
            return [];
        }

        return _commands.CommandsFor(client).Select(command => new CommandRow(command.Key, command.Parameters, command.Description)).ToArray();
    }
}
