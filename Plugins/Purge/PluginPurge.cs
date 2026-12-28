using Plus.Database;

namespace Plus.Plugins.Purge;

/// <summary>The part of a purge that works in the database of the hotel.</summary>
internal sealed partial class PluginPurge(IDatabase database)
{
    private readonly IDatabase _database = database;
}
