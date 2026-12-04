using Dapper;
using MySqlConnector;
using Plus.Plugin.Protocol;

namespace Plus.Plugins.Storage;

/// <summary>Compares a declared table with the database. Only new tables, columns and indexes are applied; nothing is dropped or changed.</summary>
internal static class PluginSchema
{
    private const string OnlyAdditions = "Only new tables, columns and indexes are applied.";

    /// <summary>The statements that bring the database to the declaration, or a <see cref="PluginStorageException"/> for a change that is not applied.</summary>
    public static async Task<IReadOnlyList<string>> ChangesAsync(MySqlConnection connection, PluginTable table)
    {
        var columns = (await connection.QueryAsync<(string Name, string DataType, long? Length, string ColumnType)>(
            "SELECT COLUMN_NAME, DATA_TYPE, CAST(CHARACTER_MAXIMUM_LENGTH AS SIGNED), COLUMN_TYPE FROM information_schema.COLUMNS " +
            "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @name", new { name = table.SqlName })).ToList();

        if (columns.Count == 0) {
            return [Create(table)];
        }

        var indexes = (await connection.QueryAsync<(string Index, string Column, long Position)>(
            "SELECT INDEX_NAME, COLUMN_NAME, CAST(SEQ_IN_INDEX AS SIGNED) FROM information_schema.STATISTICS " +
            "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @name", new { name = table.SqlName })).ToList();
        var key = indexes.Where(i => i.Index == "PRIMARY").OrderBy(i => i.Position).Select(i => i.Column).ToList();

        if (!key.SequenceEqual(table.Key.Select(k => k.Name), StringComparer.OrdinalIgnoreCase)) {
            throw new PluginStorageException(
                $"The key of the table `{table.Name}` changed from ({string.Join(", ", key)}) to ({string.Join(", ", table.Key.Select(k => k.Name))}). {OnlyAdditions}");
        }

        var changes = new List<string>();

        foreach (var column in table.Columns) {
            var existing = columns.FirstOrDefault(c => string.Equals(c.Name, column.Name, StringComparison.OrdinalIgnoreCase));

            if (existing.Name == null) {
                changes.Add("ADD COLUMN " + column.Sql);

                continue;
            }

            var was = Describe(existing.DataType, existing.Length, existing.ColumnType);

            if (was != column.Describe) {
                throw new PluginStorageException($"The column `{column.Name}` of the table `{table.Name}` changed from {was} to {column.Describe}. {OnlyAdditions}");
            }
        }

        foreach (var column in table.Columns.Where(c => c.Index)) {
            if (!indexes.Any(i => i.Index != "PRIMARY" && i.Position == 1 && string.Equals(i.Column, column.Name, StringComparison.OrdinalIgnoreCase))) {
                changes.Add($"ADD INDEX `ix_{column.Name}` (`{column.Name}`)");
            }
        }

        return changes.Count == 0 ? [] : [$"ALTER TABLE `{table.SqlName}` {string.Join(", ", changes)}"];
    }

    private static string Create(PluginTable table)
    {
        var parts = table.Columns.Select(c => c.Sql)
            .Append($"PRIMARY KEY ({table.KeyList})")
            .Concat(table.Columns.Where(c => c.Index).Select(c => $"INDEX `ix_{c.Name}` (`{c.Name}`)"));

        // A binary collation compares texts exactly, so the keys "Ann" and "ann " are different rows.
        return $"CREATE TABLE `{table.SqlName}` ({string.Join(", ", parts)}) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_nopad_bin";
    }

    private static string Describe(string dataType, long? length, string columnType) => dataType switch
    {
        "tinyint" when columnType.StartsWith("tinyint(1)", StringComparison.Ordinal) => nameof(ColumnType.Bool),
        "int" => nameof(ColumnType.Int),
        "bigint" => nameof(ColumnType.Long),
        "double" => nameof(ColumnType.Double),
        "varchar" => $"{nameof(ColumnType.Text)}({length})",
        "datetime" => nameof(ColumnType.Time),
        _ => columnType,
    };
}
