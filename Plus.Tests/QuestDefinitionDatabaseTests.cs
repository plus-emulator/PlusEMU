using System.Data;
using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;
using Plus.Database;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.Quests;
using Xunit;

namespace Plus.Tests;

public sealed class QuestDefinitionDatabaseTests
{
    [RoomComponentDatabaseFact]
    public async Task QuestTimesKeepTheirMicrosecondsOnTheirCampaign()
    {
        using var connection = new MySqlConnection(Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE"));
        connection.Open();
        var schema = "quest_definition_" + Guid.NewGuid().ToString("N");
        connection.Execute($"CREATE DATABASE `{schema}`");

        try {
            connection.Execute($"USE `{schema}`");
            connection.Execute("""
                CREATE TABLE quests (
                    id INT UNSIGNED PRIMARY KEY, type VARCHAR(32) NOT NULL, level_num INT NOT NULL,
                    goal_type INT NOT NULL, goal_data INT UNSIGNED NOT NULL, action VARCHAR(32) NOT NULL,
                    pixel_reward INT NOT NULL, data_bit VARCHAR(2) NOT NULL, reward_type INT NOT NULL,
                    timestamp_unlock DECIMAL(20,6) NULL, timestamp_lock DECIMAL(20,6) NULL);
                INSERT INTO quests VALUES
                    (1, 'zero', 1, 9, 1, 'CHATWITHSOMEONE', 10, '', 3, 0, 0),
                    (2, 'null', 1, 9, 1, 'CHATWITHSOMEONE', 10, '', 3, NULL, -1),
                    (3, 'future', 1, 9, 1, 'CHATWITHSOMEONE', 10, '', 3,
                        1700000000.654321, 2200000000.123456);
                """);
            connection.Execute(File.ReadAllText(Path.Combine(RepositoryRoot(), "Database", "Migrations",
                "28_UseUtcQuestDefinitionTimes.sql")));
            connection.Execute(File.ReadAllText(Path.Combine(RepositoryRoot(), "Database", "Migrations",
                "183_QuestChainCodeAndSortOrder.sql")));
            connection.Execute("""
                CREATE TABLE acl_permissions (`key` VARCHAR(191) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, category VARCHAR(64) NOT NULL,
                    description VARCHAR(255) NOT NULL DEFAULT '', is_orphan TINYINT(1) NOT NULL DEFAULT 0, PRIMARY KEY (`key`));
                CREATE TABLE role_permissions (role_id INT NOT NULL, permission_key VARCHAR(191) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, PRIMARY KEY (role_id, permission_key));
                CREATE TABLE reward_tracks (id VARCHAR(64) NOT NULL, campaign_id INT NOT NULL, PRIMARY KEY (id));
                """);
            connection.Execute(File.ReadAllText(Path.Combine(RepositoryRoot(), "Database", "Migrations", "213_Campaigns.sql")));
            QuestCampaignMigrationDatabaseTests.RunMigration(connection);

            var database = new ProbeDatabase(new MySqlConnectionStringBuilder(
                Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!)
            { Database = schema, AllowZeroDateTime = true, ConvertZeroDateTime = true }.ConnectionString);
            var book = new CampaignBook(await new CampaignStore(database, NullLogger<CampaignStore>.Instance).LoadAll());
            var manager = new QuestManager(database, null!, TestLogging.For<QuestManager>(), null!, new FixedCampaigns(book.All.ToArray()),
                TimeProvider.System, DailyTaskTests.ClientList.Create([]));
            await manager.Start();

            Assert.Equal(20, manager.StartOrder);
            Assert.Null(manager.GetQuest(1)!.Schedule);
            Assert.Null(manager.GetQuest(2)!.Schedule);
            var future = book.Find(manager.GetQuest(3)!.Schedule!.Campaign)!;
            Assert.Equal(new QuestSchedule(future.Id), manager.GetQuest(3)!.Schedule);
            Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000).AddTicks(6_543_210), future.Window.StartsAt);
            Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(2_200_000_000).AddTicks(1_234_560), future.Window.EndsAt);
            Assert.Equal(future.Window.EndsAt, manager.GetQuest(3)!.ClosesAt(book));
            var pristineSchema = File.ReadAllText(Path.Combine(RepositoryRoot(), "Resources", "SQLs",
                "Original Database.sql"));
            Assert.Contains("`timestamp_unlock` datetime(6) NULL DEFAULT NULL", pristineSchema);
            Assert.Contains("`timestamp_lock` datetime(6) NULL DEFAULT NULL", pristineSchema);
            Assert.Contains("'2012-12-03 06:00:00'", pristineSchema);
            Assert.DoesNotContain("'1354514400'", pristineSchema);
        }
        finally {
            connection.Execute("USE information_schema");
            connection.Execute($"DROP DATABASE `{schema}`");
        }
    }

    [RoomComponentDatabaseFact]
    public async Task RewardTypeMigrationKeepsEveryTypeAndStoresMinusOne()
    {
        using var connection = new MySqlConnection(Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE"));
        connection.Open();
        var schema = "quest_reward_type_" + Guid.NewGuid().ToString("N");
        connection.Execute($"CREATE DATABASE `{schema}`");

        try {
            connection.Execute($"USE `{schema}`");
            connection.Execute("""
                CREATE TABLE quests (
                    id INT UNSIGNED PRIMARY KEY, type VARCHAR(32) NOT NULL DEFAULT '', level_num INT NOT NULL DEFAULT 1,
                    goal_type INT NOT NULL DEFAULT 0, goal_data INT UNSIGNED NOT NULL DEFAULT 0, action VARCHAR(32) NOT NULL DEFAULT '',
                    chain_code VARCHAR(32) NOT NULL DEFAULT 'MAIN_CHAIN', sort_order INT NOT NULL DEFAULT 1,
                    pixel_reward INT NOT NULL DEFAULT 10, data_bit VARCHAR(2) NOT NULL DEFAULT '',
                    reward_type ENUM('0','1','2','3','4','5') NOT NULL DEFAULT '0',
                    campaign_id INT NULL, opens_after_seconds INT NULL, closes_after_seconds INT NULL);
                INSERT INTO quests (id, reward_type) VALUES (1, '0'), (2, '3'), (3, '5');
                """);
            var migration = File.ReadAllText(Path.Combine(RepositoryRoot(), "Database", "Migrations", "184_QuestRewardTypeAnyActivityPointType.sql"));
            connection.Execute(migration);
            connection.Execute(migration);
            connection.Execute("INSERT INTO quests (id, reward_type) VALUES (4, -1), (5, 103)");
            connection.Execute("INSERT INTO quests (id) VALUES (6)");

            var database = new ProbeDatabase(new MySqlConnectionStringBuilder(
                Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!)
            { Database = schema }.ConnectionString);
            var manager = new QuestManager(database, null!, TestLogging.For<QuestManager>(), null!, new FixedCampaigns(), TimeProvider.System, DailyTaskTests.ClientList.Create([]));
            await manager.Start();

            Assert.Equal([0, 3, 5, -1, 103, 0], Enumerable.Range(1, 6).Select(id => manager.GetQuest(id)!.RewardType));
        }
        finally {
            connection.Execute("USE information_schema");
            connection.Execute($"DROP DATABASE `{schema}`");
        }
    }

    private sealed class ProbeDatabase(string connectionString) : IDatabase
    {
        public bool IsConnected() => true;
        public IDbConnection Connection() => new MySqlConnection(connectionString);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "Plus Emulator.csproj"))) {
            directory = directory.Parent;
        }

        return directory!.FullName;
    }
}
