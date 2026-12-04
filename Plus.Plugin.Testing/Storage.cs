using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Plus.Plugin.Testing;

internal enum ColumnKind
{
    Bool,
    Int,
    Long,
    Double,
    Text,
    Time,
}

/// <summary>One column of a table class. A cell is a long, a double or a string, as the emulator stores it.</summary>
internal sealed class ColumnModel
{
    public const int LongestText = 16_000;

    private readonly PropertyInfo _property;
    private readonly Type _type;

    public ColumnModel(PropertyInfo property, string table)
    {
        _property = property;
        _type = property.PropertyType;
        Name = property.Name;
        Kind = KindOf(_type) ?? throw new InvalidOperationException($"The column {Name} of the table '{table}' has the type {_type.Name}. A table cannot store that type.");
        Length = Kind == ColumnKind.Text ? property.GetCustomAttribute<MaxLengthAttribute>()?.Length ?? 255 : 0;
        Index = property.GetCustomAttribute<IndexAttribute>() != null;
        KeyOrder = property.GetCustomAttribute<KeyAttribute>()?.Order;
    }

    public string Name { get; }
    public ColumnKind Kind { get; }
    public int Length { get; }
    public bool Index { get; }
    public int? KeyOrder { get; set; }

    public object Get(object row) => ToCell(_property.GetValue(row));

    public void Set(object row, object cell) => _property.SetValue(row, FromCell(cell));

    public object ToCell(object? value) => Kind switch
    {
        ColumnKind.Text => value?.ToString() ?? "",
        ColumnKind.Bool => Convert.ToBoolean(value, CultureInfo.InvariantCulture) ? 1L : 0L,
        ColumnKind.Double => Convert.ToDouble(value, CultureInfo.InvariantCulture),
        ColumnKind.Time when value is DateTime time => (time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : time).Ticks,
        ColumnKind.Time => throw new ArgumentException($"The column {Name} needs a DateTime."),
        _ => Whole(value),
    };

    /// <summary>The bytes that the database counts for this column in one row.</summary>
    public int Bytes => Kind switch
    {
        ColumnKind.Bool => 1,
        ColumnKind.Int => 4,
        ColumnKind.Text => Length * 4 + (Length * 4 <= 255 ? 1 : 2),
        _ => 8,
    };

    /// <summary>Why the emulator would refuse this cell, or null.</summary>
    public string? Refusal(object cell, string table) => Kind switch
    {
        ColumnKind.Int when (long)cell is < int.MinValue or > int.MaxValue => $"The value {cell} is too large for the Int column `{Name}` of the table `{table}`.",
        ColumnKind.Double when !double.IsFinite((double)cell) => $"The column `{Name}` of the table `{table}` only holds finite numbers.",
        ColumnKind.Text when ((string)cell).Length > Length && ((string)cell).EnumerateRunes().Count() > Length => $"The text for the column `{Name}` of the table `{table}` is longer than {Length} characters.",
        _ => null,
    };

    private static long Whole(object? value) => value switch
    {
        null => 0,
        Enum choice => Convert.ToInt64(choice, CultureInfo.InvariantCulture),
        _ when IsId(value.GetType()) => (int)value.GetType().GetProperty("Value")!.GetValue(value)!,
        _ => Convert.ToInt64(value, CultureInfo.InvariantCulture),
    };

    private object FromCell(object cell) => Kind switch
    {
        ColumnKind.Text => (string)cell,
        ColumnKind.Bool => (long)cell != 0,
        ColumnKind.Double => (double)cell,
        ColumnKind.Time => new DateTime((long)cell, DateTimeKind.Utc),
        _ when _type.IsEnum => Enum.ToObject(_type, (long)cell),
        _ when IsId(_type) => Activator.CreateInstance(_type, (int)(long)cell)!,
        _ => Convert.ChangeType((long)cell, _type, CultureInfo.InvariantCulture),
    };

    private static ColumnKind? KindOf(Type type) => type switch
    {
        _ when type == typeof(bool) => ColumnKind.Bool,
        _ when type == typeof(int) => ColumnKind.Int,
        _ when type == typeof(long) => ColumnKind.Long,
        _ when type == typeof(double) => ColumnKind.Double,
        _ when type == typeof(string) => ColumnKind.Text,
        _ when type == typeof(DateTime) => ColumnKind.Time,
        _ when type.IsEnum => Enum.GetUnderlyingType(type) == typeof(long) ? ColumnKind.Long : ColumnKind.Int,
        _ when IsId(type) => ColumnKind.Int,
        _ => null,
    };

    private static bool IsId(Type type) =>
        type is { IsValueType: true, IsPrimitive: false, IsEnum: false } && type.Assembly == typeof(PlayerId).Assembly && type.GetProperty("Value")?.PropertyType == typeof(int);
}

/// <summary>How a table class maps to a table: its columns in order and its key.</summary>
internal sealed partial class TableModel
{
    /// <summary>The longest text that utf8mb4 fits into an index.</summary>
    private const int LongestIndexedText = 191;

    /// <summary>The database allows this many bytes for all columns of one row together.</summary>
    private const int WidestRow = 65_535;

    private TableModel(Type type, string name, bool playerData, string pluginId)
    {
        if (!NameRule().IsMatch(name)) {
            throw new InvalidOperationException($"The table name `{name}` must have 1 to 24 lower-case letters, digits and underscores, and start with a letter.");
        }

        if ($"plg_{pluginId}_{name}".Length > 64) {
            throw new InvalidOperationException($"The table name `{name}` is too long for the plugin `{pluginId}`.");
        }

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

        Key = Columns.Where(column => column.KeyOrder != null).OrderBy(column => column.KeyOrder).ToArray();

        if (Key.Length == 0) {
            throw new InvalidOperationException($"The table class {type.Name} has no key. Mark one property or more with [Key].");
        }

        CheckColumns();
    }

    public Type Class { get; }
    public string Name { get; }
    public bool PlayerData { get; }
    public ColumnModel[] Columns { get; }
    public ColumnModel[] Key { get; }

    public static TableModel? Of(Type type, string pluginId)
    {
        if (type.GetCustomAttribute<TableAttribute>() is { } table) {
            return new(type, table.Name, false, pluginId);
        }

        return type.GetCustomAttribute<PlayerDataAttribute>() is { } data ? new(type, data.Name, true, pluginId) : null;
    }

    public object[] Cells(object row) => Columns.Select(column => column.Get(row)).ToArray();

    /// <summary>A new player data row: an object of the class with its own default values and the player id.</summary>
    public object NewRow(PlayerId player)
    {
        var row = Activator.CreateInstance(Class)!;
        Key[0].Set(row, (long)player.Value);

        return row;
    }

    public object Row(object[] cells)
    {
        var row = Activator.CreateInstance(Class)!;

        for (var i = 0; i < Columns.Length; i++) {
            Columns[i].Set(row, cells[i]);
        }

        return row;
    }

    /// <summary>A row with the defaults of the database: zero, an empty text and 1970-01-01 for a time.</summary>
    public object[] EmptyCells() => Columns.Select(column => column.ToCell(column.Kind == ColumnKind.Time ? DateTime.UnixEpoch : null)).ToArray();

    public object[] KeyCells(object[] values)
    {
        if (values.Length != Key.Length) {
            throw new ArgumentException($"The key of the table '{Name}' has {Key.Length} values, and {values.Length} were given.");
        }

        return values.Select((value, i) => Key[i].ToCell(value)).ToArray();
    }

    public object[] KeyOf(object[] cells) => Key.Select(column => cells[Array.IndexOf(Columns, column)]).ToArray();

    public ColumnModel Column(LambdaExpression property)
    {
        var body = property.Body is UnaryExpression { NodeType: ExpressionType.Convert } convert ? convert.Operand : property.Body;

        return body is MemberExpression { Member: PropertyInfo member } && Columns.FirstOrDefault(column => column.Name == member.Name) is { } found
            ? found
            : throw new ArgumentException($"Give a column of the table '{Name}' like this: row => row.Score.");
    }

    /// <summary>Why the emulator would refuse this row, or null.</summary>
    public string? Refusal(object[] cells) => Columns.Select((column, i) => column.Refusal(cells[i], Name)).FirstOrDefault(reason => reason != null);

    /// <summary>The checks of the emulator for the columns that the plugin declares.</summary>
    private void CheckColumns()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var column in Columns) {
            if (!ColumnRule().IsMatch(column.Name)) {
                throw new InvalidOperationException($"The column name `{column.Name}` of the table `{Name}` must have 1 to 48 letters, digits and underscores, and start with a letter.");
            }

            if (column.Kind == ColumnKind.Text && column.Length is < 1 or > ColumnModel.LongestText) {
                throw new InvalidOperationException($"The text column `{column.Name}` of the table `{Name}` can hold 1 to {ColumnModel.LongestText} characters.");
            }

            if (column.Kind == ColumnKind.Text && (column.Index || Key.Contains(column)) && column.Length > LongestIndexedText) {
                throw new InvalidOperationException(
                    $"The text column `{column.Name}` of the table `{Name}` is a key or has an index, so it can hold at most {LongestIndexedText} characters.");
            }

            if (!names.Add(column.Name)) {
                throw new InvalidOperationException($"The column `{column.Name}` of the table `{Name}` is declared twice.");
            }
        }

        if (Columns.Sum(column => column.Bytes) is var width and > WidestRow) {
            throw new InvalidOperationException(
                $"A row of the table `{Name}` needs {width} bytes. The database allows {WidestRow} bytes in one row, and a text column takes 4 bytes for each character. " +
                "Make the text columns shorter.");
        }
    }

    [GeneratedRegex(@"^[a-z][a-z0-9_]{0,23}\z")]
    private static partial Regex NameRule();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,47}\z")]
    private static partial Regex ColumnRule();
}

/// <summary>Orders cells like the database: numbers by value, texts exactly, character by character.</summary>
internal sealed class CellComparer : IComparer<object>, IComparer<object[]>
{
    public static readonly CellComparer Instance = new();

    public int Compare(object? x, object? y) => (x, y) switch
    {
        (long a, long b) => a.CompareTo(b),
        (double a, double b) => a.CompareTo(b),
        (string a, string b) => string.CompareOrdinal(a, b),
        _ => 0,
    };

    public int Compare(object[]? x, object[]? y)
    {
        for (var i = 0; i < x!.Length; i++) {
            var order = Compare(x[i], y![i]);

            if (order != 0) {
                return order;
            }
        }

        return 0;
    }
}

/// <summary>The plugin's tables in memory. A row goes in and out as a copy, as through the database.</summary>
internal sealed class MemoryStorage(FakeHotel hotel, MemoryTransaction? transaction = null) : IStorage
{
    public ITable<TRow> Table<TRow>() where TRow : class, new() => new MemoryTable<TRow>(hotel, hotel.Table(typeof(TRow)), transaction);

    /// <summary>Only the storage that the work gets is part of the transaction. A write through another storage is a write of its own.</summary>
    public async ValueTask TransactionAsync(Func<IStorage, ValueTask> work)
    {
        if (transaction != null) {
            throw new InvalidOperationException("A transaction is already open here.");
        }

        await hotel.CallAsync(null, false);
        var opened = new MemoryTransaction(hotel);
        await work(new MemoryStorage(hotel, opened));
        opened.Commit();
    }
}

/// <summary>The rows as one transaction sees them. Its writes reach the tables of the hotel only when the work ends without an error.</summary>
internal sealed class MemoryTransaction(FakeHotel hotel)
{
    private readonly Dictionary<TableModel, SortedDictionary<object[], object[]>> _rows = [];
    private readonly List<(TableModel Table, object[] Key)> _written = [];

    public SortedDictionary<object[], object[]> RowsOf(TableModel table) =>
        _rows.TryGetValue(table, out var rows) ? rows : _rows[table] = new(hotel.RowsOf(table), CellComparer.Instance);

    public void Written(TableModel table, object[] key) => _written.Add((table, key));

    public void Commit()
    {
        foreach (var (table, key) in _written) {
            if (_rows[table].TryGetValue(key, out var row)) {
                hotel.RowsOf(table)[key] = row;
            }
            else {
                hotel.RowsOf(table).Remove(key);
            }
        }
    }
}

internal sealed class MemoryTable<TRow>(FakeHotel hotel, TableModel model, MemoryTransaction? transaction) : ITable<TRow> where TRow : class, new()
{
    private const int LargestLimit = 1000;
    private const int MostAnswerBytes = 1024 * 1024;

    private SortedDictionary<object[], object[]> Rows => transaction?.RowsOf(model) ?? hotel.RowsOf(model);

    public async ValueTask<TRow?> GetAsync(params object[] key)
    {
        var cells = model.KeyCells(key);
        await hotel.CallAsync(null, false);
        CheckKey(cells);

        return Rows.TryGetValue(cells, out var row) ? (TRow)model.Row(row) : null;
    }

    public async ValueTask<IReadOnlyList<TRow>> GetManyAsync(IEnumerable<object> keys)
    {
        var wanted = keys.Select(key => model.KeyCells(key as object[] ?? [key])).ToList();
        await hotel.CallAsync(null, false);

        if (wanted.Count > LargestLimit) {
            throw Invalid($"A query can ask for at most {LargestLimit} keys.");
        }

        wanted.ForEach(CheckKey);

        return Answer(wanted.Distinct(new KeyEquality()).Where(Rows.ContainsKey).Order(CellComparer.Instance).Select(key => Rows[key]));
    }

    public async ValueTask<IReadOnlyList<TRow>> RangeAsync<TValue>(Expression<Func<TRow, TValue>> column, TValue from, TValue to, int limit, bool descending = false)
    {
        var found = model.Column(column);
        var (low, high) = (found.ToCell(from), found.ToCell(to));
        await hotel.CallAsync(null, false);
        var at = Searchable(found);
        Check(found, low);
        Check(found, high);
        var rows = Rows.Values.Where(row => CellComparer.Instance.Compare(row[at], low) >= 0 && CellComparer.Instance.Compare(row[at], high) <= 0);
        var ordered = descending ? rows.OrderByDescending(row => row[at], CellComparer.Instance) : rows.OrderBy(row => row[at], CellComparer.Instance);

        return Take(ordered.ThenBy(model.KeyOf, CellComparer.Instance), limit);
    }

    public async ValueTask<IReadOnlyList<TRow>> WhereAsync<TValue>(Expression<Func<TRow, TValue>> column, TValue value, int limit)
    {
        var found = model.Column(column);
        var cell = found.ToCell(value);
        await hotel.CallAsync(null, false);
        var at = Searchable(found);
        Check(found, cell);

        return Take(Rows.Values.Where(row => CellComparer.Instance.Compare(row[at], cell) == 0).OrderBy(model.KeyOf, CellComparer.Instance), limit);
    }

    public async ValueTask<IReadOnlyList<TRow>> TopAsync<TValue>(Expression<Func<TRow, TValue>> column, int count)
    {
        var found = model.Column(column);
        await hotel.CallAsync(null, false);
        var at = Searchable(found);

        return Take(Rows.Values.OrderByDescending(row => row[at], CellComparer.Instance).ThenBy(model.KeyOf, CellComparer.Instance), count);
    }

    public async ValueTask<long> CountAsync()
    {
        await hotel.CallAsync(null, false);

        return Rows.Count;
    }

    public async ValueTask UpsertAsync(TRow row)
    {
        var cells = model.Cells(row);
        await hotel.CallAsync(null, false);
        Store(cells);
    }

    public async ValueTask<long> AddAsync(Expression<Func<TRow, long>> column, long amount, params object[] key)
    {
        var found = model.Column(column);
        var keyCells = model.KeyCells(key);
        await hotel.CallAsync(null, false);
        CheckKey(keyCells);

        if (model.Key.Contains(found) || found.Kind is not (ColumnKind.Int or ColumnKind.Long)) {
            throw Invalid($"Add needs an Int or Long column that is not a key. The column `{found.Name}` of the table `{model.Name}` is not one.");
        }

        var cells = Rows.TryGetValue(keyCells, out var stored) ? (object[])stored.Clone() : model.EmptyCells();

        for (var i = 0; i < model.Key.Length; i++) {
            cells[Array.IndexOf(model.Columns, model.Key[i])] = keyCells[i];
        }

        var at = Array.IndexOf(model.Columns, found);
        cells[at] = (long)cells[at] + amount;
        Store(cells);

        return (long)cells[at];
    }

    public async ValueTask<bool> DeleteAsync(params object[] key)
    {
        var cells = model.KeyCells(key);
        await hotel.CallAsync(null, false);
        CheckKey(cells);
        transaction?.Written(model, cells);

        return Rows.Remove(cells);
    }

    private void Store(object[] cells)
    {
        if (model.Refusal(cells) is { } reason) {
            throw Invalid(reason);
        }

        var key = model.KeyOf(cells);
        transaction?.Written(model, key);
        Rows[key] = cells;
    }

    private void CheckKey(object[] cells)
    {
        for (var i = 0; i < cells.Length; i++) {
            Check(model.Key[i], cells[i]);
        }
    }

    private void Check(ColumnModel column, object cell)
    {
        if (column.Refusal(cell, model.Name) is { } reason) {
            throw Invalid(reason);
        }
    }

    private int Searchable(ColumnModel column) =>
        column.Index || model.Key.Contains(column)
            ? Array.IndexOf(model.Columns, column)
            : throw Invalid($"Range, Where and Top need a key column or a column with an index. The column `{column.Name}` of the table `{model.Name}` has neither.");

    private List<TRow> Take(IEnumerable<object[]> rows, int limit) =>
        limit is >= 1 and <= LargestLimit
            ? Answer(rows.Take(limit))
            : throw Invalid($"The limit must be between 1 and {LargestLimit}, not {limit}.");

    /// <summary>The rows as objects, or <see cref="CallError.Invalid"/> when they are larger than the emulator sends in one answer.</summary>
    private List<TRow> Answer(IEnumerable<object[]> rows)
    {
        var found = rows.ToList();

        // The size of the answer in the format that the emulator sends: 12 bytes for each cell and 4 for each row, plus the texts as UTF-8.
        var bytes = 12 + found.Sum(row => 4 + row.Sum(cell => 12L + (cell is string text ? Encoding.UTF8.GetByteCount(text) : 0)));

        return bytes <= MostAnswerBytes
            ? found.Select(row => (TRow)model.Row(row)).ToList()
            : throw Invalid("The rows of this query are larger than 1 MB. Ask for fewer rows.");
    }

    private static PluginCallException Invalid(string message) => new(CallError.Invalid, message);

    private sealed class KeyEquality : IEqualityComparer<object[]>
    {
        public bool Equals(object[]? x, object[]? y) => CellComparer.Instance.Compare(x, y) == 0;

        public int GetHashCode(object[] key) => key.Aggregate(0, (hash, cell) => HashCode.Combine(hash, cell));
    }
}
