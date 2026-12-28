using System.Linq.Expressions;
using System.Reflection;
using Plus.Plugin;
using Plus.Plugin.Protocol;

namespace Plus.PluginHost;

/// <summary>One column of a table class: how its value goes into a cell and comes back.</summary>
internal sealed class ColumnModel
{
    private static readonly System.Globalization.CultureInfo Invariant = System.Globalization.CultureInfo.InvariantCulture;

    private readonly PropertyInfo _property;
    private readonly Type _type;

    public ColumnModel(PropertyInfo property, string table)
    {
        _property = property;
        _type = property.PropertyType;
        Name = property.Name;
        Type = TypeOf(_type) ?? throw new InvalidOperationException($"The column {Name} of the table '{table}' has the type {_type.Name}. A table cannot store that type.");
        Length = Type == ColumnType.Text ? property.GetCustomAttribute<MaxLengthAttribute>()?.Length ?? 255 : 0;
        Index = property.GetCustomAttribute<IndexAttribute>() != null;
        KeyOrder = property.GetCustomAttribute<KeyAttribute>()?.Order;
    }

    public string Name { get; }
    public ColumnType Type { get; }
    public int Length { get; }
    public bool Index { get; }

    /// <summary>The place of the column in the key as the author gave it, or null.</summary>
    public int? KeyOrder { get; set; }

    public Cell Get(object row) => ToCell(_property.GetValue(row));

    public void Set(object row, Cell cell) => _property.SetValue(row, FromCell(cell));

    public Cell ToCell(object? value) => Type switch
    {
        ColumnType.Text => new(0, value?.ToString() ?? ""),
        ColumnType.Bool => new(Convert.ToBoolean(value, Invariant) ? 1 : 0, ""),
        ColumnType.Double => new(BitConverter.DoubleToInt64Bits(Convert.ToDouble(value, Invariant)), ""),
        ColumnType.Time when value is DateTime time => new((time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : time).Ticks, ""),
        ColumnType.Time => throw new ArgumentException($"The column {Name} needs a DateTime."),
        _ => new(Whole(value), ""),
    };

    private static long Whole(object? value) => value switch
    {
        null => 0,
        Enum choice => Convert.ToInt64(choice, Invariant),
        _ when IsId(value.GetType()) => (int)value.GetType().GetProperty("Value")!.GetValue(value)!,
        _ => Convert.ToInt64(value, Invariant),
    };

    private object FromCell(Cell cell) => Type switch
    {
        ColumnType.Text => cell.Text,
        ColumnType.Bool => cell.Number != 0,
        ColumnType.Double => BitConverter.Int64BitsToDouble(cell.Number),
        ColumnType.Time => new DateTime(cell.Number, DateTimeKind.Utc),
        _ when _type.IsEnum => Enum.ToObject(_type, cell.Number),
        _ when IsId(_type) => Activator.CreateInstance(_type, (int)cell.Number)!,
        _ => Convert.ChangeType(cell.Number, _type, Invariant),
    };

    private static ColumnType? TypeOf(Type type) => type switch
    {
        _ when type == typeof(bool) => ColumnType.Bool,
        _ when type == typeof(int) => ColumnType.Int,
        _ when type == typeof(long) => ColumnType.Long,
        _ when type == typeof(double) => ColumnType.Double,
        _ when type == typeof(string) => ColumnType.Text,
        _ when type == typeof(DateTime) => ColumnType.Time,
        _ when type.IsEnum => Enum.GetUnderlyingType(type) == typeof(long) ? ColumnType.Long : ColumnType.Int,
        _ when IsId(type) => ColumnType.Int,
        _ => null,
    };

    /// <summary>A typed id of the SDK, such as a player id: a value type with one whole number.</summary>
    private static bool IsId(Type type) =>
        type is { IsValueType: true, IsPrimitive: false, IsEnum: false } && type.Assembly == typeof(PlayerId).Assembly && type.GetProperty("Value")?.PropertyType == typeof(int);
}

/// <summary>How a table class of a plugin maps to a table: its columns in order and its key.</summary>
internal sealed class TableModel
{
    private readonly ColumnModel[] _key;

    private TableModel(Type type, string name, bool playerData)
    {
        Class = type;
        Name = name;
        PlayerData = playerData;
        Columns = type.GetProperties(BindingFlags.Instance | BindingFlags.Public).Where(property => property is { CanRead: true, CanWrite: true }).OrderBy(property => property.MetadataToken)
            .Select(property => new ColumnModel(property, name)).ToArray();

        if (playerData) {
            var player = Columns.FirstOrDefault(column => column.Name == "PlayerId");

            if (player == null || type.GetProperty("PlayerId")?.PropertyType != typeof(PlayerId)) {
                throw new InvalidOperationException($"The player data class {type.Name} needs the property 'public PlayerId PlayerId {{ get; set; }}'.");
            }

            foreach (var column in Columns) {
                column.KeyOrder = column == player ? 0 : null;
            }
        }

        _key = Columns.Where(column => column.KeyOrder != null).OrderBy(column => column.KeyOrder).ToArray();

        if (_key.Length == 0) {
            throw new InvalidOperationException($"The table class {type.Name} has no key. Mark one property or more with [Key].");
        }
    }

    public Type Class { get; }
    public string Name { get; }
    public bool PlayerData { get; }
    public ColumnModel[] Columns { get; }

    /// <summary>The place of this table in the list that the plugin declared.</summary>
    public ushort Index { get; set; }

    public TableSchema Schema =>
        new(Name, PlayerData, Columns.Select(column => new Column(column.Name, column.Type, column.Length, (byte)(Array.IndexOf(_key, column) + 1), column.Index)).ToArray());

    public static TableModel? Of(Type type)
    {
        if (type.GetCustomAttribute<TableAttribute>() is { } table) {
            return new(type, table.Name, false);
        }

        return type.GetCustomAttribute<PlayerDataAttribute>() is { } data ? new(type, data.Name, true) : null;
    }

    public Cell[] Cells(object row) => Columns.Select(column => column.Get(row)).ToArray();

    public object Row(Cell[] cells)
    {
        var row = Activator.CreateInstance(Class)!;

        for (var i = 0; i < Columns.Length && i < cells.Length; i++) {
            Columns[i].Set(row, cells[i]);
        }

        return row;
    }

    /// <summary>A new row for a player who has none yet.</summary>
    public object RowOf(int playerId)
    {
        var row = Activator.CreateInstance(Class)!;
        _key[0].Set(row, new(playerId, ""));

        return row;
    }

    public Cell[] Key(object[] values)
    {
        if (values.Length != _key.Length) {
            throw new ArgumentException($"The key of the table '{Name}' has {_key.Length} values, and {values.Length} were given.");
        }

        return values.Select((value, i) => _key[i].ToCell(value)).ToArray();
    }

    public ColumnModel Column(LambdaExpression property)
    {
        var body = property.Body is UnaryExpression { NodeType: ExpressionType.Convert } convert ? convert.Operand : property.Body;

        return body is MemberExpression { Member: PropertyInfo member } && Columns.FirstOrDefault(column => column.Name == member.Name) is { } found
            ? found
            : throw new ArgumentException($"Give a column of the table '{Name}' like this: row => row.Score.");
    }
}

/// <summary>Hands work of plugin code to the plugin's queue.</summary>
internal sealed class HostQueue(PluginInstance plugin) : IPluginQueue
{
    public void Post(Func<CancellationToken, ValueTask> work) => plugin.PostWork(work);
}

/// <summary>The tables of one plugin.</summary>
internal sealed class HostStorage(PluginInstance plugin, uint transaction = 0) : IStorage
{
    public ITable<TRow> Table<TRow>() where TRow : class, new() => new HostTable<TRow>(plugin, plugin.Table(typeof(TRow)), transaction);

    public async ValueTask TransactionAsync(Func<IStorage, ValueTask> work)
    {
        if (transaction != 0) {
            throw new InvalidOperationException("A transaction is already open here.");
        }

        var opened = WireCodec.Decode<TransactionRef>(await plugin.CallAsync(CallKind.StorageBegin, []));

        try {
            await work(new HostStorage(plugin, opened.Transaction));
        }
        catch {
            try {
                await plugin.CallAsync(CallKind.StorageRollback, WireCodec.Encode(opened));
            }
            catch (PluginCallException) {
                // The emulator rolls back a transaction that nobody ends.
            }

            throw;
        }

        await plugin.CallAsync(CallKind.StorageCommit, WireCodec.Encode(opened));
    }
}

internal sealed class HostTable<TRow>(PluginInstance plugin, TableModel model, uint transaction) : ITable<TRow> where TRow : class, new()
{
    public async ValueTask<TRow?> GetAsync(params object[] key) => Rows(await Ask(TableOp.Get, arguments: model.Key(key))).FirstOrDefault();

    public async ValueTask<IReadOnlyList<TRow>> GetManyAsync(IEnumerable<object> keys) =>
        Rows(await Ask(TableOp.GetMany, rows: keys.Select(key => new Row(model.Key(key as object[] ?? [key]))).ToArray()));

    public async ValueTask<IReadOnlyList<TRow>> RangeAsync<TValue>(Expression<Func<TRow, TValue>> column, TValue from, TValue to, int limit, bool descending = false)
    {
        var found = model.Column(column);

        return Rows(await Ask(TableOp.Range, found.Name, [found.ToCell(from), found.ToCell(to)], limit, descending));
    }

    public async ValueTask<IReadOnlyList<TRow>> WhereAsync<TValue>(Expression<Func<TRow, TValue>> column, TValue value, int limit)
    {
        var found = model.Column(column);

        return Rows(await Ask(TableOp.Where, found.Name, [found.ToCell(value)], limit));
    }

    public async ValueTask<IReadOnlyList<TRow>> TopAsync<TValue>(Expression<Func<TRow, TValue>> column, int count) => Rows(await Ask(TableOp.Top, model.Column(column).Name, limit: count));

    public async ValueTask<long> CountAsync() => (await Ask(TableOp.Count)).Number;

    public async ValueTask UpsertAsync(TRow row) => await Ask(TableOp.Upsert, rows: [new(model.Cells(row))]);

    public async ValueTask<long> AddAsync(Expression<Func<TRow, long>> column, long amount, params object[] key) =>
        (await Ask(TableOp.Add, model.Column(column).Name, [.. model.Key(key), new Cell(amount, "")])).Number;

    public async ValueTask<bool> DeleteAsync(params object[] key) => (await Ask(TableOp.Delete, arguments: model.Key(key))).Number > 0;

    private async ValueTask<TableResult> Ask(TableOp op, string column = "", Cell[]? arguments = null, int limit = 0, bool descending = false, Row[]? rows = null) =>
        WireCodec.Decode<TableResult>(await plugin.CallAsync(CallKind.StorageQuery, WireCodec.Encode(new TableQuery(transaction, model.Name, op, column, arguments ?? [], limit, descending, rows ?? []))));

    private List<TRow> Rows(TableResult result) => result.Rows.Select(row => (TRow)model.Row(row.Cells)).ToList();
}

/// <summary>
/// The rows that a plugin keeps per player, for the players who are online. The emulator sends a player's rows before
/// the plugin hears of the player. Rows that changed go back to the emulator in one save, with the number of the last event they include.
/// </summary>
internal sealed class PlayerDataStore(IReadOnlyList<TableModel> tables)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<(ushort Table, int Player), Held> _rows = [];
    private readonly Dictionary<int, long> _leaving = [];
    private readonly Dictionary<int, ulong> _arrived = [];
    private long _leaves;

    public bool Any { get; } = tables.Any(table => table.PlayerData);

    /// <summary>Takes rows that the emulator read. A row that is already here is newer than the database, so it stays.</summary>
    /// <param name="login">The number of the login event that these rows belong to, or 0.</param>
    public void Take(PlayerDataRow[] rows, ulong login)
    {
        lock (_lock) {
            foreach (var row in rows) {
                _leaving.Remove(row.PlayerId);

                if (login != 0) {
                    _arrived[row.PlayerId] = login;
                }

                if (row.Table >= tables.Count || !tables[row.Table].PlayerData || _rows.ContainsKey((row.Table, row.PlayerId))) {
                    continue;
                }

                var model = tables[row.Table];
                var loaded = row.Exists ? model.Row(row.Cells) : model.RowOf(row.PlayerId);
                _rows[(row.Table, row.PlayerId)] = new(loaded, model.Cells(loaded));
            }
        }
    }

    public TData Get<TData>(int playerId) where TData : class
    {
        var model = tables.FirstOrDefault(table => table.Class == typeof(TData) && table.PlayerData)
            ?? throw new InvalidOperationException($"{typeof(TData).Name} is not a player data class of this plugin. Mark it with [PlayerData].");

        lock (_lock) {
            return _rows.TryGetValue((model.Index, playerId), out var held)
                ? (TData)held.Row
                : throw new InvalidOperationException($"The data of player {playerId} is not loaded. Player data is there for players who are online. Use a table read for other players.");
        }
    }

    /// <summary>The player logged out. The rows go after the next save that includes them.</summary>
    /// <param name="logout">The number of the logout event.</param>
    public void Leaving(int playerId, ulong logout)
    {
        lock (_lock) {
            // Rows are taken in as they arrive, ahead of the queue. Rows of a later login mean the player is back.
            if (_arrived.GetValueOrDefault(playerId) < logout) {
                _leaving[playerId] = ++_leaves;
            }
        }
    }

    /// <summary>The rows that differ from what is saved. A row that was refused is one of them until its value fits.</summary>
    public Changes Changed()
    {
        lock (_lock) {
            var changed = new List<Change>();

            foreach (var (key, held) in _rows) {
                var cells = tables[key.Table].Cells(held.Row);

                if (!cells.AsSpan().SequenceEqual(held.Saved)) {
                    changed.Add(new(key, held, cells, held.Refused != null && cells.AsSpan().SequenceEqual(held.Refused)));
                }
            }

            return new(changed, _leaving.ToArray());
        }
    }

    /// <summary>Notes the answer to a save.</summary>
    /// <param name="refused">The rows that the emulator did not store.</param>
    /// <param name="stored">False when no row at all was stored, because one was refused.</param>
    public void Answered(Changes changes, IReadOnlyCollection<(ushort Table, int Player)> refused, bool stored)
    {
        lock (_lock) {
            foreach (var (key, held, cells, _) in changes.Rows) {
                if (refused.Contains(key)) {
                    held.Refused = cells;
                }
                else if (stored) {
                    held.Saved = cells;
                    held.Refused = null;
                }
            }

            if (!stored) {
                return;
            }

            // A player who logged in again, or out a second time, since this save started keeps the rows. So does one with a refused row.
            foreach (var (player, leave) in changes.Leaving) {
                if (_leaving.TryGetValue(player, out var current) && current == leave && !refused.Any(row => row.Player == player)) {
                    _leaving.Remove(player);
                    _arrived.Remove(player);

                    foreach (var key in _rows.Keys.Where(key => key.Player == player).ToList()) {
                        _rows.Remove(key);
                    }
                }
            }
        }
    }

    /// <param name="Again">True when the emulator refused these same cells before.</param>
    public readonly record struct Change((ushort Table, int Player) Key, Held Held, Cell[] Cells, bool Again);

    /// <summary>What one save has to store, and the players whose rows go after it.</summary>
    public sealed record Changes(IReadOnlyList<Change> Rows, KeyValuePair<int, long>[] Leaving);

    public sealed class Held(object row, Cell[] saved)
    {
        public object Row { get; } = row;

        /// <summary>The cells as the database has them. A new row that nobody changed is not saved.</summary>
        public Cell[] Saved { get; set; } = saved;

        /// <summary>The cells that the emulator refused last, or null.</summary>
        public Cell[]? Refused { get; set; }
    }
}
