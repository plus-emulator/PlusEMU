using Dapper;
using Plus.Database;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

/// <summary>Reads the public data of players from the database, for players who are not online.</summary>
internal sealed class PluginProfileStore(IDatabase database)
{
    private const string Columns = "id AS Id, username AS Username, look AS Look, gender AS Gender, motto AS Motto";

    /// <summary>The players with these ids, and the player with this name when it is not empty. A player who does not exist has no entry.</summary>
    public async Task<IReadOnlyList<PlayerSnapshot>> ReadAsync(IReadOnlyList<int> ids, string name)
    {
        var rows = new List<Row>();
        using var connection = database.Connection();

        if (ids.Count > 0) {
            rows.AddRange(await connection.QueryAsync<Row>($"SELECT {Columns} FROM users WHERE id IN @ids", new { ids }));
        }

        if (name.Length > 0) {
            rows.AddRange(await connection.QueryAsync<Row>($"SELECT {Columns} FROM users WHERE username = @name LIMIT 1", new { name }));
        }

        return rows.DistinctBy(row => row.Id).Select(row => new PlayerSnapshot(row.Id, row.Username ?? "", row.Look ?? "", row.Gender ?? "", row.Motto ?? "", 0)).ToList();
    }

    private sealed class Row
    {
        public int Id { get; set; }
        public string? Username { get; set; }
        public string? Look { get; set; }
        public string? Gender { get; set; }
        public string? Motto { get; set; }
    }
}
