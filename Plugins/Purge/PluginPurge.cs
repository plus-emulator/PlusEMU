using Plus.Database;

namespace Plus.Plugins.Purge;

/// <summary>The part of a purge that works in the database of the hotel.</summary>
internal sealed partial class PluginPurge(IDatabase database)
{
    private readonly IDatabase _database = database;

    /// <summary>Called with each place that a purge reaches. A test stops the purge there.</summary>
    public Action<string>? Checkpoint { get; set; }
}
