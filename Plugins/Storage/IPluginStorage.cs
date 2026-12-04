using Plus.Plugin.Protocol;

namespace Plus.Plugins.Storage;

/// <summary>A storage error with a text that is safe to show to the plugin author. It names no SQL and no table of the hotel.</summary>
internal sealed class PluginStorageException(string message) : Exception(message);

/// <summary>
/// The tables of plugins in the hotel's database. The emulator writes all SQL itself, with parameters.
/// A plugin only reaches tables that it declared; their names are <c>plg_&lt;plugin id&gt;_&lt;name&gt;</c>.
/// </summary>
internal interface IPluginStorage
{
    /// <summary>
    /// Creates the tables of a plugin and adds new columns and indexes. A column that changed its type, or a key that changed,
    /// fails with a <see cref="PluginStorageException"/>. After this call the plugin can use these tables and no others.
    /// </summary>
    Task DeclareAsync(string pluginId, IReadOnlyList<TableSchema> tables);

    /// <summary>Runs one query. With a transaction number other than 0 it is part of that open transaction.</summary>
    Task<TableResult> QueryAsync(string pluginId, TableQuery query);

    /// <summary>Opens a transaction over the plugin's own tables and returns its number. It is rolled back when it stays open too long.</summary>
    Task<uint> BeginAsync(string pluginId);

    Task CommitAsync(string pluginId, uint transaction);

    Task RollbackAsync(string pluginId, uint transaction);

    /// <summary>Rolls back every transaction that a plugin left open, for example when its process ended.</summary>
    void Abandon(string pluginId);

    /// <summary>The rows of these players in every player data table of the plugin. A player without a row gets a row with <c>Exists</c> false.</summary>
    Task<PlayerDataRow[]> LoadPlayerDataAsync(string pluginId, IReadOnlyList<int> playerIds);

    /// <summary>
    /// Stores the rows and the number of the last event that they include, in one transaction.
    /// A row with a value that does not fit its column is left out. The answer names each such row and says why.
    /// </summary>
    Task<RefusedRow[]> SavePlayerDataAsync(string pluginId, ulong lastEvent, IReadOnlyList<PlayerDataRow> rows);

    /// <summary>The event number of the last save of this plugin, or 0.</summary>
    Task<ulong> LastEventAsync(string pluginId);

    /// <summary>Takes a once-only key for a plugin. Returns false when the key is already taken.</summary>
    /// <param name="keepForever">False for a key that may be forgotten after the keep time.</param>
    Task<bool> TryClaimAsync(string pluginId, string key, bool keepForever);

    /// <summary>Gives a key back, because the action it guarded failed.</summary>
    Task ReleaseAsync(string pluginId, string key);
}
