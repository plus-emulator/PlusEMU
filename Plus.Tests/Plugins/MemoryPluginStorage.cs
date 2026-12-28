using Plus.HabboHotel.Users.Grants;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Plus.Plugins.Storage;

namespace Plus.Tests.Plugins;

/// <summary>Plugin tables kept in memory, with the same rules as the real storage as far as the tests of the plugin process need them.</summary>
internal sealed class MemoryPluginStorage : IPluginStorage
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Dictionary<string, Table>> _tables = [];
    private readonly Dictionary<string, TableSchema[]> _declared = [];
    private readonly Dictionary<string, ulong> _lastEvent = [];
    private readonly Dictionary<string, ulong> _wholeEvent = [];
    private readonly HashSet<(string Plugin, string Key)> _keys = [];
    private readonly Dictionary<uint, (string Plugin, Dictionary<string, Table> Tables)> _open = [];
    private uint _lastTransaction;

    /// <summary>While true, every save of player data fails.</summary>
    public volatile bool FailSaves;

    /// <summary>While true, the number of the last saved event cannot be read.</summary>
    public volatile bool FailEventReads;

    /// <summary>How long a read of player rows takes, as a slow database would.</summary>
    public TimeSpan LoadDelay { get; set; }

    public int Saves;
    public int Loads;

    /// <summary>While true, every read of player rows fails.</summary>
    public volatile bool FailLoads;

    /// <summary>While set, a save waits for it before it is stored, as a slow database would.</summary>
    public volatile TaskCompletionSource? HoldSave;
    public int SavesHeld;

    /// <summary>While set, a change of tables waits for it, as a slow database would.</summary>
    public volatile TaskCompletionSource? HoldDeclare;
    public int DeclaresHeld;

    /// <summary>Runs after a read of player rows saw the tables and before the rows go back.</summary>
    public volatile Action? AfterLoad;

    public TableSchema[] Declared(string pluginId)
    {
        lock (_lock) {
            return _declared.GetValueOrDefault(pluginId) ?? [];
        }
    }

    /// <summary>The cells of a stored row, or null. The key is given as numbers.</summary>
    public Cell[]? Row(string pluginId, string table, params long[] key)
    {
        lock (_lock) {
            return _tables.GetValueOrDefault(pluginId)?.GetValueOrDefault(table)?.Rows.GetValueOrDefault(string.Join("|", key.Select(number => number + ":")));
        }
    }

    public ulong LastEvent(string pluginId)
    {
        lock (_lock) {
            return _lastEvent.GetValueOrDefault(pluginId);
        }
    }

    public async Task DeclareAsync(string pluginId, IReadOnlyList<TableSchema> tables)
    {
        if (HoldDeclare is { } hold) {
            Interlocked.Increment(ref DeclaresHeld);
            await hold.Task;
        }

        lock (_lock) {
            if (tables.FirstOrDefault(table => table.Columns.All(column => column.KeyOrder == 0)) is { Name: not null } keyless) {
                throw new PluginStorageException($"The table `{keyless.Name}` has no key.");
            }

            _declared[pluginId] = tables.ToArray();
            var own = _tables.TryGetValue(pluginId, out var existing) ? existing : _tables[pluginId] = [];

            foreach (var schema in tables) {
                own[schema.Name] = new(schema, own.GetValueOrDefault(schema.Name)?.Rows ?? []);
            }
        }
    }

    public Task<TableResult> QueryAsync(string pluginId, TableQuery query)
    {
        lock (_lock) {
            var tables = query.Transaction == 0 ? _tables.GetValueOrDefault(pluginId) : Open(pluginId, query.Transaction);

            if (tables == null || !tables.TryGetValue(query.Table, out var table)) {
                throw new PluginStorageException($"The table `{query.Table}` is not declared.");
            }

            return Task.FromResult(table.Run(query));
        }
    }

    public Task<uint> BeginAsync(string pluginId)
    {
        lock (_lock) {
            var copy = (_tables.GetValueOrDefault(pluginId) ?? []).ToDictionary(pair => pair.Key, pair => pair.Value.Copy());
            _open[++_lastTransaction] = (pluginId, copy);

            return Task.FromResult(_lastTransaction);
        }
    }

    public Task CommitAsync(string pluginId, uint transaction)
    {
        lock (_lock) {
            _tables[pluginId] = Open(pluginId, transaction);
            _open.Remove(transaction);
        }

        return Task.CompletedTask;
    }

    public Task RollbackAsync(string pluginId, uint transaction)
    {
        lock (_lock) {
            Open(pluginId, transaction);
            _open.Remove(transaction);
        }

        return Task.CompletedTask;
    }

    public void Abandon(string pluginId)
    {
        lock (_lock) {
            foreach (var number in _open.Where(open => open.Value.Plugin == pluginId).Select(open => open.Key).ToList()) {
                _open.Remove(number);
            }
        }
    }

    public int OpenTransactions
    {
        get
        {
            lock (_lock) {
                return _open.Count;
            }
        }
    }

    public async Task<PlayerDataRow[]> LoadPlayerDataAsync(string pluginId, IReadOnlyList<int> playerIds)
    {
        await Task.Delay(LoadDelay);

        if (FailLoads) {
            throw new PluginStorageException("The read failed on purpose.");
        }

        var rows = Read(pluginId, playerIds);
        AfterLoad?.Invoke();

        return rows;
    }

    private PlayerDataRow[] Read(string pluginId, IReadOnlyList<int> playerIds)
    {
        lock (_lock) {
            Loads++;
            var declared = _declared.GetValueOrDefault(pluginId) ?? [];
            var rows = new List<PlayerDataRow>();

            for (var index = 0; index < declared.Length; index++) {
                if (!declared[index].PlayerData) {
                    continue;
                }

                foreach (var player in playerIds) {
                    var cells = _tables[pluginId][declared[index].Name].Rows.GetValueOrDefault(player + ":");
                    rows.Add(new((ushort)index, player, cells != null, cells ?? []));
                }
            }

            return rows.ToArray();
        }
    }

    public async Task<RefusedRow[]> SavePlayerDataAsync(string pluginId, ulong lastEvent, IReadOnlyList<PlayerDataRow> rows, RefusedRow[]? leftOut = null, bool whole = false)
    {
        if (HoldSave is { } hold) {
            Interlocked.Increment(ref SavesHeld);
            await hold.Task;
        }

        lock (_lock) {
            if (FailSaves) {
                throw new PluginStorageException("The save failed on purpose.");
            }

            var declared = _declared[pluginId];
            var checkedTables = PluginTable.Parse(pluginId, declared);
            var refused = new List<RefusedRow>(leftOut ?? []);
            var fitting = new List<PlayerDataRow>();

            foreach (var row in rows.Where(row => row.Exists)) {
                // Like the real storage, a row with a value that does not fit is left out and named in the answer.
                try {
                    for (var i = 0; i < row.Cells.Length; i++) {
                        checkedTables[row.Table].Columns[i].Value(row.Cells[i], checkedTables[row.Table]);
                    }
                }
                catch (PluginStorageException e) {
                    refused.Add(new(row.Table, row.PlayerId, e.Message));

                    continue;
                }

                fitting.Add(row);
            }

            if (whole && refused.Count > 0) {
                return refused.ToArray();
            }

            foreach (var row in fitting) {
                _tables[pluginId][declared[row.Table].Name].Rows[row.PlayerId + ":"] = row.Cells;
            }

            if (refused.Count == 0) {
                _wholeEvent[pluginId] = Math.Max(lastEvent, _wholeEvent.GetValueOrDefault(pluginId));
            }

            _lastEvent[pluginId] = Math.Max(lastEvent, _lastEvent.GetValueOrDefault(pluginId));
            Saves++;

            return refused.ToArray();
        }
    }

    public Task<ulong> LastEventAsync(string pluginId) => Task.FromResult(LastEvent(pluginId));

    public Task<ulong> SavedEventAsync(string pluginId)
    {
        if (FailEventReads) {
            throw new InvalidOperationException("The read failed on purpose.");
        }

        lock (_lock) {
            return Task.FromResult(_wholeEvent.GetValueOrDefault(pluginId));
        }
    }

    public async Task<CallOutcome> GrantAsync(string pluginId, string key, bool keepForever, Func<PluginGrantKey?, Task<CallOutcome>> apply)
    {
        lock (_lock) {
            if (_keys.Contains((pluginId, key))) {
                return CallStatus.AlreadyDone;
            }
        }

        var result = await apply(null);

        if (result.Status == CallStatus.Ok) {
            lock (_lock) {
                _keys.Add((pluginId, key));
            }
        }

        return result;
    }

    private Dictionary<string, Table> Open(string pluginId, uint transaction) =>
        _open.TryGetValue(transaction, out var open) && open.Plugin == pluginId ? open.Tables : throw new PluginStorageException("The transaction is not open.");

    private sealed class Table(TableSchema schema, Dictionary<string, Cell[]> rows)
    {
        public Dictionary<string, Cell[]> Rows { get; } = rows;

        public Table Copy() => new(schema, Rows.ToDictionary(row => row.Key, row => row.Value.ToArray()));

        public TableResult Run(TableQuery query) => query.Op switch
        {
            TableOp.Get => Found(Rows.TryGetValue(KeyOf(query.Arguments), out var row) ? [row] : []),
            TableOp.GetMany => Found(query.Rows.Select(key => Rows.GetValueOrDefault(KeyOf(key.Cells))).Where(row => row != null)!),
            TableOp.Range => Found(Ordered(query.Column, query.Descending).Where(row => Compare(query.Column, row, query.Arguments[0]) >= 0 && Compare(query.Column, row, query.Arguments[1]) <= 0).Take(query.Limit)),
            TableOp.Where => Found(Ordered(query.Column, false).Where(row => Compare(query.Column, row, query.Arguments[0]) == 0).Take(query.Limit)),
            TableOp.Top => Found(Ordered(query.Column, true).Take(query.Limit)),
            TableOp.Count => new(Rows.Count, []),
            TableOp.Upsert => Put(query.Rows[0].Cells),
            TableOp.Add => Add(query),
            TableOp.Delete => new(Rows.Remove(KeyOf(query.Arguments)) ? 1 : 0, []),
            _ => throw new PluginStorageException("The query is not known."),
        };

        private static TableResult Found(IEnumerable<Cell[]> rows) => new(0, rows.Select(cells => new Row(cells)).ToArray());

        private TableResult Put(Cell[] cells)
        {
            Rows[KeyOf(KeyColumns().Select(index => cells[index]).ToArray())] = cells;

            return new(0, []);
        }

        private TableResult Add(TableQuery query)
        {
            var key = query.Arguments[..^1];
            var column = Index(query.Column);

            if (!Rows.TryGetValue(KeyOf(key), out var cells)) {
                cells = schema.Columns.Select(_ => new Cell(0, "")).ToArray();
                var position = 0;

                foreach (var index in KeyColumns()) {
                    cells[index] = key[position++];
                }

                Rows[KeyOf(key)] = cells;
            }

            cells[column] = new(cells[column].Number + query.Arguments[^1].Number, "");

            return new(cells[column].Number, []);
        }

        private IEnumerable<int> KeyColumns() => schema.Columns.Select((column, index) => (column, index)).Where(pair => pair.column.KeyOrder > 0).OrderBy(pair => pair.column.KeyOrder).Select(pair => pair.index);

        private static string KeyOf(Cell[] key) => string.Join("|", key.Select(cell => cell.Number + ":" + cell.Text));

        private int Index(string column)
        {
            var index = Array.FindIndex(schema.Columns, candidate => candidate.Name == column);

            return index >= 0 ? index : throw new PluginStorageException($"The table `{schema.Name}` has no column `{column}`.");
        }

        private IEnumerable<Cell[]> Ordered(string column, bool descending)
        {
            var index = Index(column);

            if (schema.Columns[index] is { Index: false, KeyOrder: 0 }) {
                throw new PluginStorageException($"The column `{column}` of the table `{schema.Name}` has no index.");
            }

            var ordered = Rows.Values.OrderBy(row => row, Comparer<Cell[]>.Create((left, right) => Compare(column, left, right[index])));

            return descending ? ordered.Reverse() : ordered;
        }

        private int Compare(string column, Cell[] row, Cell value)
        {
            var index = Index(column);

            return schema.Columns[index].Type switch
            {
                ColumnType.Text => string.CompareOrdinal(row[index].Text, value.Text),
                ColumnType.Double => BitConverter.Int64BitsToDouble(row[index].Number).CompareTo(BitConverter.Int64BitsToDouble(value.Number)),
                _ => row[index].Number.CompareTo(value.Number),
            };
        }
    }
}
