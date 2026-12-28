using Plus.HabboHotel.Users.Grants;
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

    /// <summary>Forgets the tables that a plugin declared. The plugin has to declare them again.</summary>
    void Forget(string pluginId) { }

    /// <summary>The rows of these players in every player data table of the plugin. A player without a row gets a row with <c>Exists</c> false.</summary>
    Task<PlayerDataRow[]> LoadPlayerDataAsync(string pluginId, IReadOnlyList<int> playerIds);

    /// <summary>
    /// Stores the rows and the number of the last event that they include, in one transaction.
    /// A row with a value that does not fit its column is left out. The answer names each such row and says why.
    /// </summary>
    /// <param name="leftOut">The rows that the plugin process could not send. They count as refused.</param>
    /// <param name="whole">True to store nothing at all when a row is refused.</param>
    Task<RefusedRow[]> SavePlayerDataAsync(string pluginId, ulong lastEvent, IReadOnlyList<PlayerDataRow> rows, RefusedRow[]? leftOut = null, bool whole = false);

    /// <summary>The event number of the last save of this plugin, or 0.</summary>
    Task<ulong> LastEventAsync(string pluginId);

    /// <summary>The event number of the last save of this plugin that was stored with every row, or 0.</summary>
    Task<ulong> SavedEventAsync(string pluginId);

    Task<CallOutcome> GrantAsync(string pluginId, string key, bool keepForever, Func<PluginGrantKey?, Task<CallOutcome>> apply);
}
