using Dapper;
using MySqlConnector;
using Plus.Database;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>The public data of players who are not online, read from a real MariaDB.</summary>
public sealed class PluginProfileStoreTests
{
    [FoundationSchemaDatabaseFact]
    public async Task PlayersAreFoundByIdAndByName()
    {
        var server = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        var schema = "plugin_profile_tests_" + Guid.NewGuid().ToString("N");
        await using var admin = new MySqlConnection(server);
        await admin.ExecuteAsync($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");

        try {
            var database = new RawDatabase(new MySqlConnectionStringBuilder(server) { Database = schema }.ConnectionString);
            using var connection = database.Connection();
            connection.Execute("CREATE TABLE users(id INT NOT NULL PRIMARY KEY, username VARCHAR(125) NOT NULL, look VARCHAR(255) NULL, gender ENUM('M','F') NOT NULL DEFAULT 'M', motto VARCHAR(50) NULL)");
            connection.Execute("INSERT INTO users VALUES (42,'Frank','hr-100','M','hello'),(77,'Grace',NULL,'F',NULL),(78,'Hal','hr-3','M','x')");
            var store = new PluginProfileStore(database);

            Assert.Equal([new(42, "Frank", "hr-100", "M", "hello", 0), new(77, "Grace", "", "F", "", 0)], (await store.ReadAsync([77, 42, 999], "")).OrderBy(player => player.Id));
            Assert.Equal([new PlayerSnapshot(78, "Hal", "hr-3", "M", "x", 0)], await store.ReadAsync([], "hal"));
            Assert.Empty(await store.ReadAsync([], "Nobody"));
            Assert.Empty(await store.ReadAsync([], ""));
        }
        finally {
            await admin.ExecuteAsync($"DROP DATABASE `{schema}`");
        }
    }

    private sealed class RawDatabase(string connectionString) : IDatabase
    {
        public bool IsConnected() => true;

        public System.Data.IDbConnection Connection() => new MySqlConnection(connectionString);
    }
}
