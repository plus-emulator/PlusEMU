using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MySqlConnector;
using Plus.Database;
using Plus.HabboHotel.Users.Grants;
using Plus.Plugin.Protocol;

namespace Plus.Plugins.Storage;

/// <summary>
/// Plugin tables in MariaDB, with a small pool of its own and a short statement time limit,
/// so plugins cannot use up the hotel's connections.
/// </summary>
internal sealed partial class PluginStorage : IPluginStorage
{
    private const int PlayerChunk = 500;
    private const int KeyTextLength = 191;
    private const string ClaimKey = "claim a once-only key";

    private const int OldKeysPerDelete = 5000;
    private static readonly TimeSpan WarningInterval = TimeSpan.FromSeconds(60);

    private readonly string _connectionString;
    private readonly string _ownConnectionString;
    private readonly PluginOptions _options;
    private readonly ILogger<PluginStorage> _logger;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, PluginTable[]> _declared = new(StringComparer.Ordinal);

    // The failures of the last 60 seconds that are in the log, with the time of their warning.
    private readonly Dictionary<(string Plugin, string Action, Type Error, int? Number), long> _warned = [];

    public PluginStorage(IOptions<DatabaseConfiguration> database, IOptions<PluginOptions> options, ILogger<PluginStorage> logger, TimeProvider clock)
        : this(new MySqlConnectionStringBuilder
        {
            Server = database.Value.Hostname,
            Port = database.Value.Port,
            Database = database.Value.Name,
            UserID = database.Value.Username,
            Password = database.Value.Password,
            SslMode = MySqlSslMode.None,
            Pooling = true,
            MinimumPoolSize = 0,
            ConnectionTimeout = 10,
        }.ConnectionString, options.Value, logger, clock)
    { }

    internal PluginStorage(string connectionString, PluginOptions options, ILogger<PluginStorage> logger, TimeProvider clock)
    {
        _connectionString = new MySqlConnectionStringBuilder(connectionString)
        {
            MaximumPoolSize = (uint)Math.Max(1, options.StoragePoolSize),
            DefaultCommandTimeout = (uint)Math.Max(1, options.StorageStatementSeconds),
        }.ConnectionString;

        // The rows of players are read and saved over connections that the queries of plugins cannot use up.
        _ownConnectionString = new MySqlConnectionStringBuilder(_connectionString)
        {
            MaximumPoolSize = (uint)Math.Clamp(options.StoragePoolSize / 2, 2, 8),
            ApplicationName = "plus-plugin-player-data",
        }.ConnectionString;
        _options = options;
        _logger = logger;
        _clock = clock;
    }

    public async Task DeclareAsync(string pluginId, IReadOnlyList<TableSchema> tables)
    {
        var declared = PluginTable.Parse(pluginId, tables);

        await Guard(pluginId, "create the tables", async () =>
        {
            await using var connection = await OpenAsync(own: true);
            var changes = new List<string>();

            foreach (var table in declared) {
                changes.AddRange(await PluginSchema.ChangesAsync(connection, table));
            }

            // A change runs once, when a plugin starts. A new index on a large table takes longer than a query on a game path may.
            foreach (var change in changes) {
                await connection.ExecuteAsync(change, commandTimeout: Math.Max(1, _options.StorageSchemaSeconds));
            }

            return 0;
        });

        _declared[pluginId] = declared;
    }

    public async Task<TableResult> QueryAsync(string pluginId, TableQuery query)
    {
        var table = Table(pluginId, query.Table);
        var run = PluginQuery.Build(table, query);

        return await RunAsync(pluginId, query.Transaction, $"run {query.Op} on the table `{table.Name}`", run);
    }

    public async Task<PlayerDataRow[]> LoadPlayerDataAsync(string pluginId, IReadOnlyList<int> playerIds)
    {
        var tables = Tables(pluginId).Where(t => t.PlayerData).ToArray();
        var ids = playerIds.Distinct().ToArray();

        if (tables.Length == 0 || ids.Length == 0) {
            return [];
        }

        var found = await Guard(pluginId, "load the player data", async () =>
        {
            await using var connection = await OpenAsync(own: true);
            var rows = new Dictionary<(int Table, int Player), Cell[]>();

            foreach (var table in tables) {
                foreach (var chunk in ids.Chunk(PlayerChunk)) {
                    var statement = new PluginStatement();
                    statement.Sql = $"SELECT {table.ColumnList} FROM `{table.SqlName}` WHERE `{PluginTable.PlayerIdColumn}` IN ({string.Join(", ", chunk.Select(id => statement.Add(id)))})";

                    foreach (var row in await statement.ReadAsync(connection, null, table)) {
                        rows[(table.Position, (int)row.Cells[table.FirstKeyPosition].Number)] = row.Cells;
                    }
                }
            }

            return rows;
        });

        return playerIds.SelectMany(player => tables.Select(table => found.TryGetValue((table.Position, player), out var cells)
            ? new PlayerDataRow((ushort)table.Position, player, true, cells)
            : new PlayerDataRow((ushort)table.Position, player, false, []))).ToArray();
    }

    public async Task<RefusedRow[]> SavePlayerDataAsync(string pluginId, ulong lastEvent, IReadOnlyList<PlayerDataRow> rows)
    {
        var tables = Tables(pluginId);
        var upserts = new List<PluginStatement>();
        var refused = new List<RefusedRow>();

        foreach (var group in rows.Where(r => r.Exists).GroupBy(r => r.Table)) {
            var table = group.Key < tables.Length && tables[group.Key].PlayerData
                ? tables[group.Key]
                : throw new PluginStorageException($"The player data names table {group.Key}, which is not a player data table of the plugin.");
            var fitting = new List<Cell[]>();

            foreach (var row in group) {
                var cells = (Cell[])(row.Cells ?? []).Clone();

                if (cells.Length != table.Columns.Length) {
                    throw new PluginStorageException($"A row of the table `{table.Name}` has {table.Columns.Length} values, not {cells.Length}.");
                }

                // The player id of the row wins over its PlayerId cell.
                cells[table.FirstKeyPosition] = new Cell(row.PlayerId, string.Empty);

                // One value that does not fit must not stop the rows of all other players.
                if (table.WhyNot(cells) is { } reason) {
                    refused.Add(new(row.Table, row.PlayerId, reason));
                }
                else {
                    fitting.Add(cells);
                }
            }

            upserts.AddRange(fitting.Chunk(PlayerChunk).Select(chunk => PluginQuery.Upsert(table, chunk)));
        }

        await Guard(pluginId, "save the player data", async () =>
        {
            await using var connection = await OpenAsync(own: true);
            await using var transaction = await connection.BeginTransactionAsync();

            foreach (var upsert in upserts) {
                await upsert.ExecuteAsync(connection, transaction);
            }

            // The number never goes back, also when a new process saves before it got its first event.
            await connection.ExecuteAsync("INSERT INTO plugin_storage_state (plugin_id, last_event) VALUES (@pluginId, @lastEvent) " +
                                          "ON DUPLICATE KEY UPDATE last_event = GREATEST(last_event, VALUES(last_event))", new { pluginId, lastEvent }, transaction);
            await transaction.CommitAsync();

            return 0;
        });

        return [.. refused];
    }

    public async Task<ulong> LastEventAsync(string pluginId)
    {
        PluginTable.CheckPluginId(pluginId);

        return await Guard(pluginId, "read the last saved event", async () =>
        {
            await using var connection = await OpenAsync(own: true);

            return await connection.ExecuteScalarAsync<ulong?>("SELECT last_event FROM plugin_storage_state WHERE plugin_id = @pluginId", new { pluginId }) ?? 0;
        });
    }

    public async Task<CallOutcome> GrantAsync(string pluginId, string key, bool keepForever, Func<PluginGrantKey?, Task<CallOutcome>> apply)
    {
        PluginTable.CheckPluginId(pluginId);
        var hash = KeyHash(key);

        // A replay must succeed even if the player can no longer afford the action.
        var done = await Guard(pluginId, ClaimKey, async () =>
        {
            await using var connection = await OpenAsync();

            return await connection.ExecuteScalarAsync<bool>("SELECT EXISTS(SELECT 1 FROM plugin_once_keys WHERE plugin_id = @pluginId AND key_hash = @hash)",
                new { pluginId, hash });
        });

        if (done) {
            return CallStatus.AlreadyDone;
        }

        var text = key.Length <= KeyTextLength ? key : key[..(char.IsHighSurrogate(key[KeyTextLength - 1]) ? KeyTextLength - 1 : KeyTextLength)];

        try {
            return await apply(new PluginGrantKey(pluginId, hash, text, keepForever, _clock.GetUtcNow().UtcDateTime));
        }
        catch (PluginGrantKey.ClaimFailed error) {
            if (error.InnerException is MySqlException { ErrorCode: MySqlErrorCode.DuplicateKeyEntry }) {
                return CallStatus.AlreadyDone;
            }

            throw StorageError(pluginId, ClaimKey, error);
        }
    }

    /// <summary>Deletes the once-only keys that are older than <see cref="PluginOptions.OnceKeyDays"/> and not kept for ever. Returns how many.</summary>
    public async Task<int> DeleteOldOnceKeysAsync()
    {
        await using var connection = await OpenAsync(own: true);
        var before = _clock.GetUtcNow().UtcDateTime.AddDays(-_options.OnceKeyDays);
        var deleted = 0;

        // Many old keys are deleted in parts, so no part runs into the time limit of a query.
        while (true) {
            var part = await connection.ExecuteAsync($"DELETE FROM plugin_once_keys WHERE keep_forever = 0 AND created_at < @before LIMIT {OldKeysPerDelete}", new { before });
            deleted += part;

            if (part < OldKeysPerDelete) {
                return deleted;
            }
        }
    }

    private static byte[] KeyHash(string key) =>
        string.IsNullOrEmpty(key) ? throw new PluginStorageException("A once-only key cannot be empty.") : SHA256.HashData(Encoding.UTF8.GetBytes(key));

    private PluginTable[] Tables(string pluginId) =>
        _declared.TryGetValue(pluginId, out var tables) ? tables : throw new PluginStorageException("The plugin has not declared any tables.");

    private PluginTable Table(string pluginId, string name) =>
        Tables(pluginId).FirstOrDefault(t => t.Name == name) ?? throw new PluginStorageException($"The table `{name}` is not declared.");

    /// <param name="own">True for work of the emulator itself: tables at a start, and the rows of players.</param>
    private async Task<MySqlConnection> OpenAsync(bool own = false)
    {
        var connection = new MySqlConnection(own ? _ownConnectionString : _connectionString);

        try {
            await connection.OpenAsync();

            return connection;
        }
        catch {
            await connection.DisposeAsync();

            throw;
        }
    }

    private async Task<T> RunAsync<T>(string pluginId, uint transaction, string action, Func<MySqlConnection, MySqlTransaction?, Task<T>> work)
    {
        if (transaction != 0) {
            return await UseAsync(pluginId, transaction, action, work);
        }

        return await Guard(pluginId, action, async () =>
        {
            await using var connection = await OpenAsync();

            return await work(connection, null);
        });
    }

    /// <summary>Runs database work. A database error leaves as a <see cref="PluginStorageException"/> with a text that names no SQL.</summary>
    private async Task<T> Guard<T>(string pluginId, string action, Func<Task<T>> work)
    {
        try {
            return await work();
        }
        catch (Exception e) when (e is not PluginStorageException) {
            throw StorageError(pluginId, action, e);
        }
    }

    private PluginStorageException StorageError(string pluginId, string action, Exception error)
    {
        if (IsNewFailure(pluginId, action, error)) {
            _logger.LogWarning(error, "Plugin {Plugin} storage could not {Action}", pluginId, action);
        }

        return new PluginStorageException(TookTooLong(error)
            ? $"The storage could not {action}. The query took too long and was stopped."
            : $"The storage could not {action}.");
    }

    private bool IsNewFailure(string pluginId, string action, Exception error)
    {
        var number = (error as MySqlException ?? error.InnerException as MySqlException)?.Number;

        lock (_warned) {
            foreach (var (failure, at) in _warned) {
                if (_clock.GetElapsedTime(at) >= WarningInterval) {
                    _warned.Remove(failure);
                }
            }

            return _warned.TryAdd((pluginId, action, error.GetType(), number), _clock.GetTimestamp());
        }
    }

    private static bool TookTooLong(Exception e) => e switch
    {
        MySqlException { ErrorCode: MySqlErrorCode.CommandTimeoutExpired or MySqlErrorCode.LockWaitTimeout or MySqlErrorCode.QueryTimeout } => true,
        MySqlException { Number: 1969 } => true, // MariaDB max_statement_time
        TimeoutException or OperationCanceledException => true,
        _ => e.InnerException != null && TookTooLong(e.InnerException),
    };
}
