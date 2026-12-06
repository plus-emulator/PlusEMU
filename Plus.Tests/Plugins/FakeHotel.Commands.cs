using System.Collections.Concurrent;
using Plus.Plugin.Protocol;

namespace Plus.Tests.Plugins;

internal sealed partial class FakeHotel
{
    /// <summary>The commands that each player may use in this hotel. A player who is not here is not online.</summary>
    public ConcurrentDictionary<int, CommandRow[]> CommandLists { get; } = new();

    /// <summary>The ids of the players whose commands plugins asked for, in order.</summary>
    public ConcurrentQueue<int> CommandAsks { get; } = new();

    public IReadOnlyList<CommandRow> CommandsOf(int playerId)
    {
        CommandAsks.Enqueue(playerId);

        return CommandLists.GetValueOrDefault(playerId) ?? [];
    }
}
