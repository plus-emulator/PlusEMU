using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;
using Plus.Communication.RCON.Commands.Hotel;
using Plus.Database;
using Plus.Database.Migrator;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.Friends;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Quests;
using Plus.Plugin;
using Xunit;

namespace Plus.Tests;

public sealed class QuestCampaignMigrationDatabaseTests(CampaignSchema fresh) : IClassFixture<CampaignSchema>
{
    public const string Migration = "Database/Migrations/215_QuestsOnCampaigns.sql";

    /// <summary>Runs migration 215 statement by statement, the way the migrator does.</summary>
    public static void RunMigration(MySqlConnection connection)
    {
        if (connection.State != System.Data.ConnectionState.Open) {
            connection.Open();
        }

        foreach (var statement in SqlScript.Split(File.ReadAllText(HabbiconPacketTests.Repo(Migration)))) {
            connection.Execute(statement);
        }
    }
    private const int Day = 86_400;
    private static readonly DateTime XmasStart = new(2012, 12, 1, 6, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime GamesEnd = new(2026, 12, 31, 23, 59, 59, DateTimeKind.Utc);

    [RoomComponentDatabaseFact]
    public async Task TheMigrationPutsEachTimedQuestGroupOnItsOwnCampaignAndRunsTwice()
    {
        var migrated = "quests_migrated_" + Guid.NewGuid().ToString("N");
        using var server = fresh.Server();
        server.Execute($"CREATE DATABASE `{migrated}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");
        var connectionString = new MySqlConnectionStringBuilder(fresh.ConnectionString) { Database = migrated }.ConnectionString;

        try {
            var before = DateTime.UtcNow.AddSeconds(-1);
            var old = new List<OldQuest>();

            using (var connection = new MySqlConnection(connectionString)) {
                connection.Execute(OldSchema);
                connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/213_Campaigns.sql")));
                connection.Execute("INSERT INTO campaigns (code, name, enabled) VALUES ('clash', 'Calendar', 0), ('busy', 'Busy', 0), ('busy_quests', 'Busy quests', 0)");

                for (var day = 1; day <= 30; day++) {
                    old.Add(new(300 + day, "xmas2012_" + day, XmasStart.AddDays(day - 1), XmasStart.AddDays(day)));
                }

                for (var number = 1; number <= 25; number++) {
                    old.Add(new(181 + number, "dec26_games", null, GamesEnd));
                }

                old.AddRange([
                    new(2, "identity", null, null),
                    new(3, "social", null, null),
                    new(400, "clash_1", new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), new(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc)),
                    new(401, "mixed", null, new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
                    new(402, "mixed", null, new(2030, 2, 1, 0, 0, 0, DateTimeKind.Utc)),
                    new(403, "backwards", new(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc), new(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc)),
                    new(404, "Odd-Name_1", new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), new(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc)),
                    new(405, "open_end_1", new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), new(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc)),
                    new(406, "open_end_2", new(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), null),
                    new(407, "summer", null, null),
                    new(408, "summer_1", new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc), new(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc)),
                    new(409, "far_1", new(2012, 1, 1, 0, 0, 0, DateTimeKind.Utc), new(2099, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
                    new(410, "far_2", new(2012, 1, 1, 0, 0, 0, DateTimeKind.Utc), null),
                    new(331, "xmas2012_31", null, null),
                    new(411, "busy_1", new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc), new(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc)),
                ]);

                foreach (var quest in old) {
                    connection.Execute("INSERT INTO quests (id, type, level_num, goal_type, goal_data, action, timestamp_unlock, timestamp_lock) " +
                        "VALUES (@Id, @Category, 1, 30, 1, 'x', @Unlock, @Lock)", quest);
                }

                RunMigration(connection);
                RunMigration(connection);
            }

            var after = DateTime.UtcNow.AddSeconds(1);

            using (var connection = new MySqlConnection(connectionString)) {
                var campaigns = connection.Query<(string Code, bool Enabled, DateTime? StartsAt, DateTime? EndsAt)>(
                    "SELECT code, enabled, starts_at, ends_at FROM campaigns").ToDictionary(row => row.Code);

                Assert.Equal(["backwards", "busy", "busy_quests", "busy_quests_2", "clash", "clash_quests", "dec26_games", "far", "mixed", "odd_name", "open_end", "summer", "xmas2012"], campaigns.Keys.Order());
                Assert.Equal<(bool, DateTime?, DateTime?)>((false, XmasStart, XmasStart.AddDays(30)), (campaigns["xmas2012"].Enabled, campaigns["xmas2012"].StartsAt, campaigns["xmas2012"].EndsAt));
                Assert.Equal<(bool, DateTime?, DateTime?)>((true, null, GamesEnd), (campaigns["dec26_games"].Enabled, campaigns["dec26_games"].StartsAt, campaigns["dec26_games"].EndsAt));
                Assert.Equal<(bool, DateTime?, DateTime?)>((false, null, null), (campaigns["clash"].Enabled, campaigns["clash"].StartsAt, campaigns["clash"].EndsAt));
                Assert.True(campaigns["clash_quests"].Enabled);
                Assert.InRange(campaigns["mixed"].StartsAt!.Value, before, after);
                Assert.Equal(new DateTime(2030, 2, 1, 0, 0, 0), campaigns["mixed"].EndsAt);
                Assert.Equal<(bool, DateTime?, DateTime?)>((false, new DateTime(2026, 12, 10, 0, 0, 0), null),
                    (campaigns["backwards"].Enabled, campaigns["backwards"].StartsAt, campaigns["backwards"].EndsAt));
                Assert.Null(campaigns["open_end"].EndsAt);

                var rows = connection.Query<(int Id, string? Code, int? Opens, int? Closes)>(
                    "SELECT q.id, c.code, q.opens_after_seconds, q.closes_after_seconds FROM quests q LEFT JOIN campaigns c ON c.id = q.campaign_id").ToDictionary(row => row.Id);

                Assert.Equal<(string?, int?, int?)>(("xmas2012", null, Day), (rows[301].Code, rows[301].Opens, rows[301].Closes));
                Assert.Equal<(string?, int?, int?)>(("xmas2012", Day, 2 * Day), (rows[302].Code, rows[302].Opens, rows[302].Closes));
                Assert.Equal<(string?, int?, int?)>(("xmas2012", 29 * Day, null), (rows[330].Code, rows[330].Opens, rows[330].Closes));
                Assert.All(Enumerable.Range(182, 25), id => Assert.Equal<(string?, int?, int?)>(("dec26_games", null, null), (rows[id].Code, rows[id].Opens, rows[id].Closes)));
                Assert.Equal<(string?, int?, int?)>((null, null, null), (rows[2].Code, rows[2].Opens, rows[2].Closes));
                Assert.Equal<(string?, int?, int?)>((null, null, null), (rows[3].Code, rows[3].Opens, rows[3].Closes));
                Assert.Equal<(string?, string?, string?)>(("clash_quests", "mixed", "odd_name"), (rows[400].Code, rows[401].Code, rows[404].Code));
                Assert.Equal<(string?, string?)>((null, "summer"), (rows[407].Code, rows[408].Code));
                Assert.Equal("busy_quests_2", rows[411].Code);
                Assert.Equal<(string?, int?, int?)>(("far", null, int.MaxValue), (rows[409].Code, rows[409].Opens, rows[409].Closes));
                Assert.Equal<(string?, int?, int?)>(("xmas2012", null, 0), (rows[331].Code, rows[331].Opens, rows[331].Closes));
                Assert.Equal(0, connection.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'quests' AND COLUMN_NAME LIKE 'timestamp%'"));
            }

            Assert.Equal(Columns(server, fresh.Schema), Columns(server, migrated));
            Assert.Equal(Indexes(server, fresh.Schema), Indexes(server, migrated));

            var database = new HabbiconDatabaseTests.TestDatabase(connectionString);
            var stored = new CampaignBook(await new CampaignStore(database, NullLogger<CampaignStore>.Instance).LoadAll());
            Assert.All(stored.All.Where(campaign => campaign.Code.Value is not ("clash" or "busy" or "busy_quests")), campaign => Assert.Equal(CampaignContent.Quests, campaign.Contents));

            // The old windows had no switch, so every campaign is switched on to compare them.
            var book = new CampaignBook(stored.All.Select(campaign => campaign with { Window = campaign.Window with { Enabled = true } }));
            var manager = new QuestManager(database, CatalogSnapshotTestSupport.Proxy<IMessengerDataLoader>((_, _) => null), NullLogger<QuestManager>.Instance,
                null!, new FixedCampaigns(book.All.ToArray()), TimeProvider.System, DailyTaskTests.ClientList.Create([]));
            await manager.Start();

            // The list never showed xmas2012, so a day without times stays closed. An offset past 2080 stops at the largest int.
            foreach (var quest in old.Where(quest => quest.Id is not (331 or 409))) {
                var loaded = manager.GetQuest(quest.Id)!;

                if (quest.Lock is { } locks && !(quest.Unlock >= locks)) {
                    Assert.Equal(new DateTimeOffset(locks), loaded.ClosesAt(book));
                }

                foreach (var at in Probes(quest, after)) {
                    var open = !(quest.Unlock > at) && !(quest.Lock <= at);
                    Assert.True(open == loaded.IsOpen(book, new DateTimeOffset(at)), $"quest {quest.Id} at {at:O}");
                }
            }
        }
        finally {
            server.Execute($"DROP DATABASE `{migrated}`");
        }
    }

    [RoomComponentDatabaseFact]
    public async Task TheFreshInstallPutsTheXmas2012QuestsOnADisabledCampaign()
    {
        using (var connection = fresh.Open()) {
            Assert.Equal(0, connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM quests q LEFT JOIN campaigns c ON c.id = q.campaign_id WHERE q.type LIKE 'xmas2012%' AND (c.code IS NULL OR c.code <> 'xmas2012')"));
            Assert.Equal(0, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM quests WHERE type NOT LIKE 'xmas2012%' AND campaign_id IS NOT NULL"));
            Assert.Equal(12, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM quests WHERE id IN (156, 157, 158, 159, 160, 161, 162, 163, 164, 165, 166, 181) AND closes_after_seconds = 0"));
        }

        var book = new CampaignBook(await new CampaignStore(fresh.Database(), NullLogger<CampaignStore>.Instance).LoadAll());
        var xmas = book.Find(Code("xmas2012"))!;

        Assert.False(xmas.Window.Enabled);
        Assert.Equal(CampaignContent.Quests, xmas.Contents);
        Assert.Equal(CampaignContent.RewardTrack, book.Find(Code("introduction"))!.Contents);
    }

    [Fact]
    public async Task TheRconQuestReloadReadsTheCampaignsAgain()
    {
        var campaigns = new FixedCampaigns();

        Assert.True(await new ReloadQuestsCommand(campaigns).TryExecute([]));
        Assert.Equal(1, campaigns.Reloads);
    }

    [RoomComponentDatabaseFact]
    public void Xmas2012WithoutAnyTimeStaysHidden()
    {
        var schema = "quests_untimed_" + Guid.NewGuid().ToString("N");
        using var server = fresh.Server();
        server.Execute($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");

        try {
            using var connection = new MySqlConnection(new MySqlConnectionStringBuilder(fresh.ConnectionString) { Database = schema }.ConnectionString);
            connection.Execute(OldSchema);
            connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/213_Campaigns.sql")));
            connection.Execute("INSERT INTO quests (id, type) VALUES (143, 'xmas2012_1'), (144, 'xmas2012_2'), (6, 'social')");
            RunMigration(connection);
            RunMigration(connection);

            Assert.Equal(["6||", "143|xmas2012|0", "144|xmas2012|0"], connection.Query<string>(
                "SELECT CONCAT(q.id, '|', IFNULL(c.code, ''), '|', IFNULL(q.closes_after_seconds, '')) FROM quests q LEFT JOIN campaigns c ON c.id = q.campaign_id ORDER BY q.id"));
            Assert.Equal((1, 0), connection.QuerySingle<(int, int)>("SELECT COUNT(*), MAX(enabled) FROM campaigns"));
        }
        finally {
            server.Execute($"DROP DATABASE `{schema}`");
        }
    }

    [RoomComponentDatabaseFact]
    public async Task AQuestContentChangeReloadsTheQuests()
    {
        var clients = new List<GameClient>();
        QuestManager? manager = null;
        var services = new ServiceCollection();
        services.AddSingleton<IGameClientManager>(DailyTaskTests.ClientList.Create(clients));
        services.AddSingleton(_ => manager!);
        manager = new QuestManager(fresh.Database(), CatalogSnapshotTestSupport.Proxy<IMessengerDataLoader>((_, _) => null), NullLogger<QuestManager>.Instance,
            null!, new FixedCampaigns(), TimeProvider.System, DailyTaskTests.ClientList.Create([]));
        await manager.Start();
        var id = 90_000 + Random.Shared.Next(9_999);

        try {
            using (var connection = fresh.Open()) {
                connection.Execute("INSERT INTO quests (id, type, level_num, goal_type, goal_data, action) VALUES (@id, 'reload_probe', 1, 9, 1, 'CHAT')", new { id });
            }

            Assert.Null(manager.GetQuest(id));
            await new QuestCampaignListener(services.BuildServiceProvider()).CampaignsChanged(
                new CampaignChange(CampaignBook.Empty, CampaignBook.Empty, [], [], CampaignContent.Quests));

            Assert.Equal("reload_probe", manager.GetQuest(id)!.Category);
        }
        finally {
            using var connection = fresh.Open();
            connection.Execute("DELETE FROM quests WHERE id = @id", new { id });
        }
    }

    // A new hotel imports FreshInstall.sql and then runs every migration again, so the quest migrations meet the new quest shape.
    [SchemaMigrationDatabaseFact]
    public async Task ANewHotelStartsWithTheQuestsOnCampaigns()
    {
        var server = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(SchemaMigrationDatabaseFactAttribute.Variable));
        var schema = "quests_new_hotel_" + Guid.NewGuid().ToString("N");
        using var root = new MySqlConnection(server.ConnectionString);
        root.Execute($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");

        try {
            var migrator = new SchemaMigrator(new DatabaseConfiguration
            {
                Hostname = server.Server,
                Port = server.Port,
                Username = server.UserID,
                Password = server.Password,
                Name = schema,
                Migrations = new MigrationConfiguration { DumpCommand = string.Empty },
            }, NullLogger<SchemaMigrator>.Instance, MigrationScripts.Load(), () => File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql")));

            Assert.True(await migrator.Run(MigrationMode.Startup));

            var connectionString = new MySqlConnectionStringBuilder(server.ConnectionString) { Database = schema }.ConnectionString;
            using var connection = new MySqlConnection(connectionString);
            var book = new CampaignBook(await new CampaignStore(new HabbiconDatabaseTests.TestDatabase(connectionString), NullLogger<CampaignStore>.Instance).LoadAll());

            Assert.False(book.IsLive(book.Find(Code("xmas2012"))!.Id, DateTimeOffset.UtcNow));
            Assert.Equal(0, connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM quests q LEFT JOIN campaigns c ON c.id = q.campaign_id WHERE q.type LIKE 'xmas2012%' AND (c.code IS NULL OR c.code <> 'xmas2012')"));
            Assert.Equal(1, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM campaigns WHERE code LIKE 'xmas2012%'"));
        }
        finally {
            root.Execute($"DROP DATABASE `{schema}`");
        }
    }

    private sealed record OldQuest(int Id, string Category, DateTime? Unlock, DateTime? Lock);

    // Each bound, the moment before it, and now. A quest without its own start opens at its campaign start, so it is compared from the migration on.
    private static IEnumerable<DateTime> Probes(OldQuest quest, DateTime migratedAt)
    {
        var probes = new List<DateTime> { migratedAt, migratedAt.AddDays(400) };

        foreach (var bound in new[] { quest.Unlock, quest.Lock }.OfType<DateTime>()) {
            probes.AddRange([bound.AddSeconds(-1), bound]);
        }

        return probes.Where(at => quest.Unlock != null || at >= migratedAt);
    }

    private const string OldSchema = """
        CREATE TABLE acl_permissions (`key` VARCHAR(191) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, category VARCHAR(64) NOT NULL,
            description VARCHAR(255) NOT NULL DEFAULT '', is_orphan TINYINT(1) NOT NULL DEFAULT 0, PRIMARY KEY (`key`));
        CREATE TABLE role_permissions (role_id INT NOT NULL, permission_key VARCHAR(191) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, PRIMARY KEY (role_id, permission_key));
        CREATE TABLE reward_tracks (id VARCHAR(64) NOT NULL, campaign_id INT NOT NULL, PRIMARY KEY (id));
        CREATE TABLE `quests` (
          `id` int(10) unsigned NOT NULL AUTO_INCREMENT,
          `type` varchar(32) NOT NULL DEFAULT '',
          `level_num` int(11) NOT NULL DEFAULT 0,
          `goal_type` int(10) NOT NULL DEFAULT 0,
          `goal_data` int(10) unsigned NOT NULL DEFAULT 0,
          `action` varchar(32) NOT NULL DEFAULT '',
          `chain_code` varchar(32) NOT NULL DEFAULT 'MAIN_CHAIN',
          `sort_order` int(11) NOT NULL DEFAULT 1,
          `pixel_reward` int(11) NOT NULL DEFAULT 10,
          `data_bit` varchar(2) NOT NULL DEFAULT '',
          `reward_type` int(11) NOT NULL DEFAULT 0,
          `timestamp_unlock` datetime(6) DEFAULT NULL,
          `timestamp_lock` datetime(6) DEFAULT NULL,
          PRIMARY KEY (`id`)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;
        """;

    private static string[] Columns(MySqlConnection server, string schema) => server.Query<string>(
        "SELECT CONCAT_WS('|', COLUMN_NAME, ORDINAL_POSITION, COLUMN_TYPE, IS_NULLABLE, IFNULL(COLUMN_DEFAULT, 'none'), EXTRA, COLUMN_KEY) " +
        "FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = @schema AND TABLE_NAME = 'quests' ORDER BY ORDINAL_POSITION",
        new { schema }).ToArray();

    private static string[] Indexes(MySqlConnection server, string schema) => server.Query<string>(
        "SELECT CONCAT_WS('|', INDEX_NAME, SEQ_IN_INDEX, COLUMN_NAME, NON_UNIQUE) FROM information_schema.STATISTICS " +
        "WHERE TABLE_SCHEMA = @schema AND TABLE_NAME = 'quests' ORDER BY INDEX_NAME, SEQ_IN_INDEX",
        new { schema }).ToArray();

    private static CampaignCode Code(string text) => CampaignCode.TryParse(text, out var code) ? code : throw new ArgumentException(text);
}
