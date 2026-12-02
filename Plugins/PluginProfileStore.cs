using Plus.Database;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

/// <summary>Reads the public data of players from the database, for players who are not online.</summary>
internal sealed class PluginProfileStore(IDatabase database)
{
    /// <summary>The players with these ids, and the player with this name when it is not empty. A player who does not exist has no entry.</summary>
    public Task<IReadOnlyList<PlayerSnapshot>> ReadAsync(IReadOnlyList<int> ids, string name) => throw new NotImplementedException();
}
