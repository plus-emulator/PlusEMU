using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Plus.Database;
using Plus.Plugin.Protocol;

namespace Plus.Plugins.Storage;

internal sealed class PluginStorage : IPluginStorage
{
    public PluginStorage(IOptions<DatabaseConfiguration> database, IOptions<PluginOptions> options, ILogger<PluginStorage> logger, TimeProvider clock)
        : this(string.Empty, options.Value, logger, clock) { }

    internal PluginStorage(string connectionString, PluginOptions options, ILogger<PluginStorage> logger, TimeProvider clock) { }

    public Task DeclareAsync(string pluginId, IReadOnlyList<TableSchema> tables) => throw new NotImplementedException();

    public Task<TableResult> QueryAsync(string pluginId, TableQuery query) => throw new NotImplementedException();

    public Task<uint> BeginAsync(string pluginId) => throw new NotImplementedException();

    public Task CommitAsync(string pluginId, uint transaction) => throw new NotImplementedException();

    public Task RollbackAsync(string pluginId, uint transaction) => throw new NotImplementedException();

    public void Abandon(string pluginId) => throw new NotImplementedException();

    public Task<PlayerDataRow[]> LoadPlayerDataAsync(string pluginId, IReadOnlyList<int> playerIds) => throw new NotImplementedException();

    public Task SavePlayerDataAsync(string pluginId, ulong lastEvent, IReadOnlyList<PlayerDataRow> rows) => throw new NotImplementedException();

    public Task<ulong> LastEventAsync(string pluginId) => throw new NotImplementedException();

    public Task<bool> TryClaimAsync(string pluginId, string key, bool keepForever) => throw new NotImplementedException();

    public Task ReleaseAsync(string pluginId, string key) => throw new NotImplementedException();

    /// <summary>Deletes the once-only keys that are older than <see cref="PluginOptions.OnceKeyDays"/> and not kept for ever. Returns how many.</summary>
    public Task<int> DeleteOldOnceKeysAsync() => throw new NotImplementedException();
}
