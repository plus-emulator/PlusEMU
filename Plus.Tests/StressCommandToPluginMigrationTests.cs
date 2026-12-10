using System.Text.RegularExpressions;
using Dapper;
using MySqlConnector;
using Xunit;

namespace Plus.Tests;

public sealed class StressCommandToPluginMigrationTests
{
    private const string Migration = "Database/Migrations/186_StressCommandToPlugin.sql";

    [RoomComponentDatabaseFact]
    public void TheGrantsOfTheStressCommandMoveToTheKeysOfTheStressPlugin()
    {
        InSchema(connection =>
        {
            var sql = File.ReadAllText(HabbiconPacketTests.Repo(Migration));
            connection.Execute(sql);
            connection.Execute(sql);

            Assert.Equal([5, 9], connection.Query<int>("SELECT role_id FROM role_permissions WHERE permission_key = 'stress.spawn' ORDER BY role_id"));
            Assert.Equal([9], connection.Query<int>("SELECT role_id FROM role_permissions WHERE permission_key = 'stress.any_room' ORDER BY role_id"));
            Assert.Equal([(100, "grant", "test"), (101, "deny", "")],
                connection.Query<(int, string, string)>("SELECT user_id, effect, reason FROM user_permissions WHERE permission_key = 'stress.spawn' ORDER BY user_id"));
            Assert.Empty(connection.Query<int>("SELECT role_id FROM role_permissions WHERE permission_key = 'command.stress'"));
            Assert.Empty(connection.Query<int>("SELECT user_id FROM user_permissions WHERE permission_key = 'command.stress'"));
            Assert.Empty(connection.Query<string>("SELECT `key` FROM acl_permissions WHERE `key` = 'command.stress'"));
            Assert.Equal(["room.owner.any"], connection.Query<string>("SELECT `key` FROM acl_permissions"));
        });
    }

    [Fact]
    public void TheFreshInstallHasNoStressCommandAndGivesTheOwnerRoleThePluginKeys()
    {
        var fresh = File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql"));

        Assert.DoesNotContain("'command.stress'", fresh);
        Assert.Equal(["9"], Regex.Matches(fresh, @"\((\d+),'stress\.spawn'\)").Select(match => match.Groups[1].Value));
        Assert.Equal(["9"], Regex.Matches(fresh, @"\((\d+),'stress\.any_room'\)").Select(match => match.Groups[1].Value));
    }

    private static void InSchema(Action<MySqlConnection> run)
    {
        var options = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!);
        using var admin = new MySqlConnection(options.ConnectionString);
        admin.Open();
        var schema = "stress_plugin_" + Guid.NewGuid().ToString("N");
        admin.Execute($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");

        try {
            options.Database = schema;
            using var connection = new MySqlConnection(options.ConnectionString);
            connection.Open();
            connection.Execute("""
                CREATE TABLE acl_permissions (`key` VARCHAR(191) NOT NULL PRIMARY KEY, category VARCHAR(64) NOT NULL) ENGINE=InnoDB;
                CREATE TABLE role_permissions (role_id INT NOT NULL, permission_key VARCHAR(191) NOT NULL, PRIMARY KEY (role_id, permission_key)) ENGINE=InnoDB;
                CREATE TABLE user_permissions (user_id INT NOT NULL, permission_key VARCHAR(191) NOT NULL, effect ENUM('grant','deny') NOT NULL,
                    granted_by INT NULL, reason VARCHAR(512) NOT NULL DEFAULT '', expires_at DATETIME(6) NULL, created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
                    PRIMARY KEY (user_id, permission_key)) ENGINE=InnoDB;
                INSERT INTO acl_permissions VALUES ('command.stress', 'command'), ('room.owner.any', 'room');
                INSERT INTO role_permissions VALUES (1, 'room.owner.any'), (5, 'command.stress'), (9, 'command.stress'), (9, 'room.owner.any');
                INSERT INTO user_permissions (user_id, permission_key, effect, reason) VALUES (100, 'command.stress', 'grant', 'test'), (101, 'command.stress', 'deny', '');
                """);
            run(connection);
        }
        finally {
            admin.Execute($"DROP DATABASE IF EXISTS `{schema}`");
        }
    }
}
