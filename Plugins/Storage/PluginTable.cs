using System.Text.RegularExpressions;
using Plus.Plugin.Protocol;

namespace Plus.Plugins.Storage;

/// <summary>A checked column of a plugin table. Its name is safe to put into SQL between backticks.</summary>
internal sealed record PluginColumn(string Name, ColumnType Type, int Length, bool Index)
{
    public const int LongestText = 16_000;

    /// <summary>The longest text that utf8mb4 fits into an index.</summary>
    public const int LongestIndexedText = 191;

    public string Sql => $"`{Name}` {SqlType} NOT NULL DEFAULT {SqlDefault}";

    public string Describe => Type == ColumnType.Text ? $"Text({Length})" : Type.ToString();

    /// <summary>The bytes that MariaDB counts for this column in one row. utf8mb4 takes up to 4 bytes per character, plus 1 or 2 bytes for the length.</summary>
    public int Bytes => Type switch
    {
        ColumnType.Bool => 1,
        ColumnType.Int => 4,
        ColumnType.Text => Length * 4 + (Length * 4 <= 255 ? 1 : 2),
        _ => 8,
    };

    private string SqlType => Type switch
    {
        ColumnType.Bool => "TINYINT(1)",
        ColumnType.Int => "INT",
        ColumnType.Long => "BIGINT",
        ColumnType.Double => "DOUBLE",
        ColumnType.Text => $"VARCHAR({Length})",
        _ => "DATETIME(6)",
    };

    private string SqlDefault => Type switch
    {
        ColumnType.Text => "''",
        ColumnType.Time => "'1970-01-01 00:00:00'",
        _ => "0",
    };

    /// <summary>The value to send to the database, or a <see cref="PluginStorageException"/> when the cell does not fit.</summary>
    public object Value(Cell cell, PluginTable table)
    {
        switch (Type) {
            case ColumnType.Bool:
                return cell.Number != 0;
            case ColumnType.Int when cell.Number is < int.MinValue or > int.MaxValue:
                throw new PluginStorageException($"The value {cell.Number} is too large for the Int column `{Name}` of the table `{table.Name}`.");
            case ColumnType.Int:
                return (int)cell.Number;
            case ColumnType.Long:
                return cell.Number;
            case ColumnType.Double:
                var number = BitConverter.Int64BitsToDouble(cell.Number);

                return double.IsFinite(number)
                    ? number
                    : throw new PluginStorageException($"The column `{Name}` of the table `{table.Name}` only holds finite numbers.");
            case ColumnType.Text:
                var text = cell.Text ?? string.Empty;

                return text.Length <= Length || text.EnumerateRunes().Count() <= Length
                    ? text
                    : throw new PluginStorageException($"The text for the column `{Name}` of the table `{table.Name}` is longer than {Length} characters.");
            default:
                return cell.Number >= 0 && cell.Number <= DateTime.MaxValue.Ticks
                    ? new DateTime(cell.Number, DateTimeKind.Utc)
                    : throw new PluginStorageException($"The value of the time column `{Name}` of the table `{table.Name}` is not a valid time.");
        }
    }

    public Cell Cell(object value) => Type switch
    {
        ColumnType.Text => new Cell(0, (string)value),
        ColumnType.Double => new Cell(BitConverter.DoubleToInt64Bits(Convert.ToDouble(value)), string.Empty),
        ColumnType.Time => new Cell(((DateTime)value).Ticks, string.Empty),
        _ => new Cell(Convert.ToInt64(value), string.Empty),
    };
}

/// <summary>A checked table of a plugin, as the plugin declared it last.</summary>
/// <param name="Position">The place of the table in the plugin's declaration.</param>
internal sealed partial record PluginTable(string Name, string SqlName, bool PlayerData, PluginColumn[] Columns, PluginColumn[] Key, int Position)
{
    public const string PlayerIdColumn = "PlayerId";

    /// <summary>MariaDB allows this many bytes for all columns of one row together.</summary>
    private const int WidestRow = 65_535;

    private const int LongestTableName = 64;

    public string ColumnList => string.Join(", ", Columns.Select(c => $"`{c.Name}`"));

    public int FirstKeyPosition => Array.IndexOf(Columns, Key[0]);

    public string KeyList => string.Join(", ", Key.Select(c => $"`{c.Name}`"));

    public PluginColumn Column(string name) =>
        Columns.FirstOrDefault(c => c.Name == name) ?? throw new PluginStorageException($"The table `{Name}` has no column `{name}`.");

    public bool IsKey(PluginColumn column) => Key.Contains(column);

    /// <summary>Null when every value of the row fits its column. Otherwise the reason why the row cannot be stored.</summary>
    public string? WhyNot(Cell[] cells)
    {
        try {
            for (var i = 0; i < Columns.Length && i < cells.Length; i++) {
                Columns[i].Value(cells[i], this);
            }

            return null;
        }
        catch (PluginStorageException e) {
            return e.Message;
        }
    }

    public static void CheckPluginId(string pluginId)
    {
        if (!NameRule().IsMatch(pluginId)) {
            throw new PluginStorageException("A plugin id that names tables has 1 to 24 lower-case letters, digits and underscores, and starts with a letter.");
        }
    }

    public static PluginTable[] Parse(string pluginId, IReadOnlyList<TableSchema> tables)
    {
        CheckPluginId(pluginId);
        var parsed = new List<PluginTable>();

        foreach (var schema in tables) {
            var table = Parse(pluginId, schema, parsed.Count);

            if (parsed.Any(t => t.Name == table.Name)) {
                throw new PluginStorageException($"The table `{table.Name}` is declared twice.");
            }

            parsed.Add(table);
        }

        return [.. parsed];
    }

    private static PluginTable Parse(string pluginId, TableSchema schema, int position)
    {
        var name = schema.Name ?? string.Empty;

        if (!NameRule().IsMatch(name)) {
            throw new PluginStorageException($"The table name `{name}` must have 1 to 24 lower-case letters, digits and underscores, and start with a letter.");
        }

        var sqlName = $"plg_{pluginId}_{name}";

        if (sqlName.Length > LongestTableName) {
            throw new PluginStorageException($"The table name `{name}` is too long for the plugin `{pluginId}`.");
        }

        var columns = new List<PluginColumn>();
        var key = new List<(byte Order, PluginColumn Column)>();

        foreach (var declared in schema.Columns ?? []) {
            var column = Parse(name, declared);

            if (columns.Any(c => string.Equals(c.Name, column.Name, StringComparison.OrdinalIgnoreCase))) {
                throw new PluginStorageException($"The column `{column.Name}` of the table `{name}` is declared twice.");
            }

            if (declared.KeyOrder != 0 && key.Any(k => k.Order == declared.KeyOrder)) {
                throw new PluginStorageException($"Two key columns of the table `{name}` have the key order {declared.KeyOrder}.");
            }

            columns.Add(column);

            if (declared.KeyOrder != 0) {
                key.Add((declared.KeyOrder, column));
            }
        }

        if (key.Count == 0) {
            throw new PluginStorageException($"The table `{name}` needs a key column.");
        }

        if (columns.Sum(column => column.Bytes) is var width and > WidestRow) {
            throw new PluginStorageException(
                $"A row of the table `{name}` needs {width} bytes. The database allows {WidestRow} bytes in one row, and a text column takes 4 bytes for each character. " +
                "Make the text columns shorter.");
        }

        if (schema.PlayerData && key is not [{ Column: { Name: PlayerIdColumn, Type: ColumnType.Int } }]) {
            throw new PluginStorageException($"The player data table `{name}` must have exactly one key column: `{PlayerIdColumn}` of type Int.");
        }

        return new PluginTable(name, sqlName, schema.PlayerData, [.. columns], [.. key.OrderBy(k => k.Order).Select(k => k.Column)], position);
    }

    private static PluginColumn Parse(string table, Column declared)
    {
        var name = declared.Name ?? string.Empty;

        if (!ColumnRule().IsMatch(name)) {
            throw new PluginStorageException($"The column name `{name}` of the table `{table}` must have 1 to 48 letters, digits and underscores, and start with a letter.");
        }

        if (!Enum.IsDefined(declared.Type)) {
            throw new PluginStorageException($"The column `{name}` of the table `{table}` has an unknown type.");
        }

        if (declared.Type != ColumnType.Text) {
            return new PluginColumn(name, declared.Type, 0, declared.Index);
        }

        var length = declared.Length == 0 ? 255 : declared.Length;

        if (length is < 1 or > PluginColumn.LongestText) {
            throw new PluginStorageException($"The text column `{name}` of the table `{table}` can hold 1 to {PluginColumn.LongestText} characters.");
        }

        if ((declared.KeyOrder != 0 || declared.Index) && length > PluginColumn.LongestIndexedText) {
            throw new PluginStorageException(
                $"The text column `{name}` of the table `{table}` is a key or has an index, so it can hold at most {PluginColumn.LongestIndexedText} characters.");
        }

        return new PluginColumn(name, ColumnType.Text, length, declared.Index);
    }

    [GeneratedRegex(@"^[a-z][a-z0-9_]{0,23}\z")]
    private static partial Regex NameRule();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,47}\z")]
    private static partial Regex ColumnRule();
}
