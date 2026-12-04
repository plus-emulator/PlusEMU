using MySqlConnector;
using Plus.Plugin.Protocol;

namespace Plus.Plugins.Storage;

/// <summary>One SQL text and its parameters. Every value goes in as a parameter.</summary>
internal sealed class PluginStatement
{
    private readonly List<object> _values = [];

    public string Sql { get; set; } = string.Empty;

    /// <summary>Adds a value and returns its parameter name.</summary>
    public string Add(object value)
    {
        _values.Add(value);

        return "@p" + (_values.Count - 1);
    }

    public async Task<int> ExecuteAsync(MySqlConnection connection, MySqlTransaction? transaction)
    {
        await using var command = Command(connection, transaction);

        return await command.ExecuteNonQueryAsync();
    }

    public async Task<long> NumberAsync(MySqlConnection connection, MySqlTransaction? transaction)
    {
        await using var command = Command(connection, transaction);

        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    public async Task<Row[]> ReadAsync(MySqlConnection connection, MySqlTransaction? transaction, PluginTable table)
    {
        var rows = new List<Row>();
        await using var command = Command(connection, transaction);
        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync()) {
            rows.Add(new Row(table.Columns.Select((column, i) => column.Cell(reader.GetValue(i))).ToArray()));
        }

        return [.. rows];
    }

    private MySqlCommand Command(MySqlConnection connection, MySqlTransaction? transaction)
    {
        var command = new MySqlCommand(Sql, connection, transaction);

        for (var i = 0; i < _values.Count; i++) {
            command.Parameters.AddWithValue("@p" + i, _values[i]);
        }

        return command;
    }
}

/// <summary>Checks a query of a plugin and turns it into SQL. The checks run before any database work.</summary>
internal static class PluginQuery
{
    private const int LargestLimit = 1000;

    public static Func<MySqlConnection, MySqlTransaction?, Task<TableResult>> Build(PluginTable table, TableQuery query)
    {
        var arguments = query.Arguments ?? [];

        switch (query.Op) {
            case TableOp.Get: {
                    var select = Select(table);
                    select.Sql += $" WHERE {KeyMatch(table, select, arguments)}";

                    return async (connection, transaction) => new TableResult(0, await select.ReadAsync(connection, transaction, table));
                }
            case TableOp.GetMany:
                return GetMany(table, query.Rows ?? []);
            case TableOp.Range: {
                    var column = Searchable(table, query.Column);
                    Arguments(table, query, 2);
                    var select = Select(table);
                    var order = query.Descending ? "DESC" : "ASC";
                    select.Sql += $" WHERE `{column.Name}` BETWEEN {select.Add(column.Value(arguments[0], table))} AND {select.Add(column.Value(arguments[1], table))}" +
                                  $" ORDER BY `{column.Name}` {order}, {table.KeyList} LIMIT {Limit(query.Limit)}";

                    return Rows(table, select);
                }
            case TableOp.Where: {
                    var column = Searchable(table, query.Column);
                    Arguments(table, query, 1);
                    var select = Select(table);
                    select.Sql += $" WHERE `{column.Name}` = {select.Add(column.Value(arguments[0], table))} ORDER BY {table.KeyList} LIMIT {Limit(query.Limit)}";

                    return Rows(table, select);
                }
            case TableOp.Top: {
                    var column = Searchable(table, query.Column);
                    var select = Select(table);
                    select.Sql += $" ORDER BY `{column.Name}` DESC, {table.KeyList} LIMIT {Limit(query.Limit)}";

                    return Rows(table, select);
                }
            case TableOp.Count: {
                    var count = new PluginStatement { Sql = $"SELECT COUNT(*) FROM `{table.SqlName}`" };

                    return async (connection, transaction) => new TableResult(await count.NumberAsync(connection, transaction), []);
                }
            case TableOp.Upsert: {
                    if (query.Rows is not [var row]) {
                        throw new PluginStorageException($"An upsert on the table `{table.Name}` takes exactly one row.");
                    }

                    var upsert = Upsert(table, [row.Cells ?? []]);

                    return async (connection, transaction) =>
                    {
                        await upsert.ExecuteAsync(connection, transaction);

                        return new TableResult(0, []);
                    };
                }
            case TableOp.Add:
                return Add(table, query);
            case TableOp.Delete: {
                    var delete = new PluginStatement();
                    delete.Sql = $"DELETE FROM `{table.SqlName}` WHERE {KeyMatch(table, delete, arguments)}";

                    return async (connection, transaction) => new TableResult(await delete.ExecuteAsync(connection, transaction), []);
                }
            default:
                throw new PluginStorageException($"The table operation {(byte)query.Op} is unknown.");
        }
    }

    /// <summary>Adds the rows, or replaces every declared column of the rows with the same key.</summary>
    public static PluginStatement Upsert(PluginTable table, IEnumerable<Cell[]> rows)
    {
        var upsert = new PluginStatement();
        var values = string.Join(", ", rows.Select(cells =>
        {
            if (cells.Length != table.Columns.Length) {
                throw new PluginStorageException($"A row of the table `{table.Name}` has {table.Columns.Length} values, not {cells.Length}.");
            }

            return "(" + string.Join(", ", table.Columns.Select((column, i) => upsert.Add(column.Value(cells[i], table)))) + ")";
        }));
        var update = table.Columns.Where(c => !table.IsKey(c)).Select(c => $"`{c.Name}` = VALUES(`{c.Name}`)").DefaultIfEmpty($"`{table.Key[0].Name}` = `{table.Key[0].Name}`");
        upsert.Sql = $"INSERT INTO `{table.SqlName}` ({table.ColumnList}) VALUES {values} ON DUPLICATE KEY UPDATE {string.Join(", ", update)}";

        return upsert;
    }

    private static Func<MySqlConnection, MySqlTransaction?, Task<TableResult>> GetMany(PluginTable table, Row[] keys)
    {
        if (keys.Length > LargestLimit) {
            throw new PluginStorageException($"A query can ask for at most {LargestLimit} keys.");
        }

        if (keys.Length == 0) {
            return (_, _) => Task.FromResult(new TableResult(0, []));
        }

        var select = Select(table);
        var tuples = keys.Select(key => "(" + string.Join(", ", KeyValues(table, key.Cells ?? []).Select(select.Add)) + ")");
        select.Sql += $" WHERE ({table.KeyList}) IN ({string.Join(", ", tuples)}) ORDER BY {table.KeyList}";

        return Rows(table, select);
    }

    private static Func<MySqlConnection, MySqlTransaction?, Task<TableResult>> Add(PluginTable table, TableQuery query)
    {
        var column = table.Column(query.Column);

        if (table.IsKey(column) || column.Type is not (ColumnType.Int or ColumnType.Long)) {
            throw new PluginStorageException($"Add needs an Int or Long column that is not a key. The column `{column.Name}` of the table `{table.Name}` is not one.");
        }

        Arguments(table, query, table.Key.Length + 1);
        var arguments = query.Arguments;
        var insert = new PluginStatement();
        var key = KeyValues(table, arguments[..^1]).Select(insert.Add).ToList();
        var amount = insert.Add(column.Value(arguments[^1], table));
        insert.Sql = $"INSERT INTO `{table.SqlName}` ({table.KeyList}, `{column.Name}`) VALUES ({string.Join(", ", key)}, {amount}) " +
                     $"ON DUPLICATE KEY UPDATE `{column.Name}` = `{column.Name}` + VALUES(`{column.Name}`)";
        var read = new PluginStatement();
        read.Sql = $"SELECT `{column.Name}` FROM `{table.SqlName}` WHERE {KeyMatch(table, read, arguments[..^1])}";

        return async (connection, transaction) =>
        {
            if (transaction != null) {
                await insert.ExecuteAsync(connection, transaction);

                return new TableResult(await read.NumberAsync(connection, transaction), []);
            }

            // The row stays locked from the write to the read, so the answer is the value this call made.
            await using var own = await connection.BeginTransactionAsync();
            await insert.ExecuteAsync(connection, own);
            var value = await read.NumberAsync(connection, own);
            await own.CommitAsync();

            return new TableResult(value, []);
        };
    }

    private static Func<MySqlConnection, MySqlTransaction?, Task<TableResult>> Rows(PluginTable table, PluginStatement select) =>
        async (connection, transaction) => new TableResult(0, await select.ReadAsync(connection, transaction, table));

    private static PluginStatement Select(PluginTable table) => new() { Sql = $"SELECT {table.ColumnList} FROM `{table.SqlName}`" };

    private static string KeyMatch(PluginTable table, PluginStatement statement, Cell[] key) =>
        string.Join(" AND ", KeyValues(table, key).Select((value, i) => $"`{table.Key[i].Name}` = {statement.Add(value)}"));

    private static object[] KeyValues(PluginTable table, Cell[] key) =>
        key.Length == table.Key.Length
            ? table.Key.Select((column, i) => column.Value(key[i], table)).ToArray()
            : throw new PluginStorageException($"The key of the table `{table.Name}` has {table.Key.Length} values, not {key.Length}.");

    private static PluginColumn Searchable(PluginTable table, string name)
    {
        var column = table.Column(name);

        return column.Index || table.IsKey(column)
            ? column
            : throw new PluginStorageException($"Range, Where and Top need a key column or a column with an index. The column `{column.Name}` of the table `{table.Name}` has neither.");
    }

    private static void Arguments(PluginTable table, TableQuery query, int count)
    {
        if ((query.Arguments?.Length ?? 0) != count) {
            throw new PluginStorageException($"{query.Op} on the table `{table.Name}` takes {count} values, not {query.Arguments?.Length ?? 0}.");
        }
    }

    private static int Limit(int limit) =>
        limit is >= 1 and <= LargestLimit ? limit : throw new PluginStorageException($"The limit must be between 1 and {LargestLimit}, not {limit}.");
}
