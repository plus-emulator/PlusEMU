using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;
using Plus.Database;
using Plus.Database.Migrator;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Quests.DailyTasks;
using Plus.HabboHotel.Users;
using Plus.Plugin;
using Xunit;

namespace Plus.Tests;

public sealed class RewardTrackCampaignDatabaseTests(CampaignSchema fresh) : IClassFixture<CampaignSchema>
{
    public const string Migration = "Database/Migrations/214_RewardTracksOnCampaigns.sql";
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    [RoomComponentDatabaseFact]
    public void LostDailyClaimReplyKeepsTheDucketsAtLogout()
    {
        using var connection = fresh.Open();
        var habbo = Player(connection, 7);
        var (client, _) = HabbiconTestSupport.Client(habbo);
        connection.Execute("""
            INSERT INTO user_daily_tasks (id,user_id,task_id,day,expires_at,progress,status)
            VALUES (71,7,5,'2026-12-07','2026-12-08',1,1),(72,7,18,'2026-12-07','2026-12-08',0,0)
            """);
        var database = new MarketplaceCommitFaultDatabase(fresh.Database(), commit: true, skip: 2);
        var store = new DailyTaskStore(database, NullLogger<DailyTaskStore>.Instance);
        using var manager = new DailyTaskManager(store, TestRoomSettings.Empty, TestGameClientManager.Empty, null!, new DailyTaskTests.Clock(Now, TimeZoneInfo.Utc),
            NullLogger<DailyTaskManager>.Instance);
        manager.Load();
        manager.SendActive(client);

        var error = Record.Exception(() => manager.Claim(client, 71));
        Assert.Equal(2, connection.ExecuteScalar<int>("SELECT status FROM user_daily_tasks WHERE id=71"));
        Assert.Equal(35, UserCurrencyStore.Get(connection, 7, ActivityPointType.Duckets));
        new UserPersistenceService(fresh.Database(), TimeProvider.System, TestGameClientManager.Empty).Save(habbo);
        Assert.Equal(35, UserCurrencyStore.Get(connection, 7, ActivityPointType.Duckets));
        Assert.True(habbo.CurrencyPersistenceUncertain);
        Assert.NotNull(error);
    }

    [RoomComponentDatabaseFact]
    public Task LostTrackClaimReplyKeepsTheCreditsAtLogout() => LostTrackReply(8, premium: false, 125);

    [RoomComponentDatabaseFact]
    public Task LostPremiumReplyKeepsTheChargeAtLogout() => LostTrackReply(9, premium: true, 75);

    [RoomComponentDatabaseFact]
    public async Task PremiumUsesUnsavedEarnings()
    {
        using var connection = fresh.Open();
        var habbo = Player(connection, 10);
        connection.Execute("UPDATE users SET credits = 5 WHERE id = 10");
        var (client, _) = HabbiconTestSupport.Client(habbo);
        var database = fresh.Database();
        var campaigns = await new CampaignStore(database, NullLogger<CampaignStore>.Instance).LoadAll();
        var manager = new RewardTrackManager(NullLogger<RewardTrackManager>.Instance, database, null!, new FixedTimeProvider(Now), new FixedCampaigns(campaigns.ToArray()));
        await manager.Start();

        manager.PurchasePremium(client, "introduction");

        Assert.Equal(75, habbo.Credits);
        Assert.Equal(75, connection.ExecuteScalar<int>("SELECT credits FROM users WHERE id = 10"));
        Assert.True(connection.QuerySingle<bool>("SELECT premium FROM users_reward_tracks WHERE user_id = 10 AND track_id = 'introduction'"));
    }

    private async Task LostTrackReply(int userId, bool premium, int expected)
    {
        using var connection = fresh.Open();
        var habbo = Player(connection, userId);
        var (client, _) = HabbiconTestSupport.Client(habbo);

        if (!premium) {
            connection.Execute("INSERT INTO reward_track_prizes (track_id,id,product_item_type_id,reward_type,reward_amount) VALUES ('introduction','credits',8,'-1',25)");
        }

        var campaigns = await new CampaignStore(fresh.Database(), NullLogger<CampaignStore>.Instance).LoadAll();
        var database = new MarketplaceCommitFaultDatabase(fresh.Database(), commit: true, skip: 3);
        var manager = new RewardTrackManager(NullLogger<RewardTrackManager>.Instance, database, null!, new FixedTimeProvider(Now), new FixedCampaigns(campaigns.ToArray()));
        await manager.Start();
        manager.SendTracks(client);

        async Task Apply()
        {
            if (premium) {
                manager.PurchasePremium(client, "introduction");
            }
            else {
                await manager.Claim(client, "introduction", "credits");
            }
        }

        var lastWrite = premium ? "INSERT ON users_reward_tracks" : "UPDATE ON users";
        var receipt = premium ? "users_reward_tracks" : "users_reward_track_prizes";
        connection.Execute($"CREATE TRIGGER reject_reward BEFORE {lastWrite} FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='reward failed'");
        await Apply();
        Assert.Equal(100, habbo.Credits);
        Assert.Equal(100, connection.ExecuteScalar<int>("SELECT credits FROM users WHERE id=@userId", new { userId }));
        Assert.Equal(0, connection.ExecuteScalar<int>($"SELECT COUNT(*) FROM {receipt} WHERE user_id=@userId", new { userId }));
        connection.Execute("DROP TRIGGER reject_reward");

        var error = await Record.ExceptionAsync(Apply);
        Assert.Equal(1, connection.ExecuteScalar<int>($"SELECT COUNT(*) FROM {receipt} WHERE user_id=@userId", new { userId }));
        Assert.Equal(expected, connection.ExecuteScalar<int>("SELECT credits FROM users WHERE id=@userId", new { userId }));
        new UserPersistenceService(fresh.Database(), TimeProvider.System, TestGameClientManager.Empty).Save(habbo);
        Assert.Equal(expected, connection.ExecuteScalar<int>("SELECT credits FROM users WHERE id=@userId", new { userId }));
        Assert.True(habbo.CurrencyPersistenceUncertain);
        Assert.NotNull(error);
    }

    private static Habbo Player(MySqlConnection connection, int userId)
    {
        connection.Execute("""
            INSERT INTO users (id,username,credits) VALUES (@userId, CONCAT('player',@userId),100);
            INSERT INTO user_currencies (user_id,type,amount) VALUES (@userId,0,10);
            """, new { userId });

        return new Habbo
        {
            Id = userId,
            Credits = 100,
            Duckets = 10,
            Access = UserAccess.Empty,
            SessionStartedAt = DateTimeOffset.UtcNow,
            HabboStats = new(0, 0, 0, 0, 0, 0, 0, 0, 0, "")
        };
    }

    [RoomComponentDatabaseFact]
    public async Task TheFreshInstallGivesEveryTrackALiveCampaignWithItsCode()
    {
        using (var connection = fresh.Open()) {
            Assert.Equal(["habboween2026|habboween2026", "introduction|introduction"], connection.Query<string>(
                "SELECT CONCAT(t.id, '|', c.code) FROM reward_tracks t JOIN campaigns c ON c.id = t.campaign_id ORDER BY t.id"));
            Assert.Equal(connection.ExecuteScalar<int>("SELECT COUNT(*) FROM reward_tracks"), connection.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM reward_tracks t JOIN campaigns c ON c.id = t.campaign_id"));
        }

        var book = new CampaignBook(await new CampaignStore(fresh.Database(), NullLogger<CampaignStore>.Instance).LoadAll());
        var introduction = book.Find(Code("introduction"))!;

        Assert.True(book.IsLive(introduction.Id, Now));
        Assert.Equal(CampaignContent.RewardTrack, introduction.Contents);
    }

    [RoomComponentDatabaseFact]
    public async Task OnlyACampaignThatHoldsARewardTrackIsMarkedAsOne()
    {
        var other = "tracks_other_" + Guid.NewGuid().ToString("N")[..8];
        var cleanup = new List<string>();

        try {
            using (var connection = fresh.Open()) {
                connection.Execute("INSERT INTO campaigns (code, name, enabled) VALUES (@other, 'No tracks', 1)", new { other });
                cleanup.Add(other);
            }

            var book = new CampaignBook(await new CampaignStore(fresh.Database(), NullLogger<CampaignStore>.Instance).LoadAll());

            Assert.Equal(CampaignContent.None, book.Find(Code(other))!.Contents);
            Assert.Equal(CampaignContent.RewardTrack, book.Find(Code("introduction"))!.Contents);
        }
        finally {
            using var connection = fresh.Open();

            foreach (var code in cleanup) {
                connection.Execute("DELETE FROM campaigns WHERE code = @code", new { code });
            }
        }
    }

    [RoomComponentDatabaseFact]
    public async Task TheMigrationGivesEachTrackItsOwnCampaignAndRunsTwice()
    {
        var migrated = "tracks_migrated_" + Guid.NewGuid().ToString("N");
        using var server = fresh.Server();
        server.Execute($"CREATE DATABASE `{migrated}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");
        var connectionString = new MySqlConnectionStringBuilder(fresh.ConnectionString) { Database = migrated }.ConnectionString;

        try {
            using (var connection = new MySqlConnection(connectionString)) {
                connection.Execute("""
                    CREATE TABLE acl_permissions (`key` VARCHAR(191) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, category VARCHAR(64) NOT NULL,
                        description VARCHAR(255) NOT NULL DEFAULT '', is_orphan TINYINT(1) NOT NULL DEFAULT 0, PRIMARY KEY (`key`));
                    CREATE TABLE role_permissions (role_id INT NOT NULL, permission_key VARCHAR(191) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, PRIMARY KEY (role_id, permission_key));
                    CREATE TABLE quests (id INT UNSIGNED PRIMARY KEY, campaign_id INT NULL);
                    CREATE TABLE `reward_tracks` (
                      `id` varchar(64) NOT NULL,
                      `theme` varchar(64) NOT NULL DEFAULT 'blue',
                      `sort_order` int(11) NOT NULL DEFAULT 0,
                      `starts_at` datetime(6) DEFAULT NULL,
                      `ends_at` datetime(6) DEFAULT NULL,
                      `has_premium` tinyint(1) NOT NULL DEFAULT 0,
                      `premium_task_points_boost` double NOT NULL DEFAULT 0,
                      `premium_instant_points` int(11) NOT NULL DEFAULT 0,
                      `premium_cost_diamonds` int(11) NOT NULL DEFAULT 0,
                      `premium_cost_credits` int(11) NOT NULL DEFAULT 0,
                      `enabled` tinyint(1) NOT NULL DEFAULT 1,
                      PRIMARY KEY (`id`)
                    ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;
                    CREATE TABLE users_reward_tracks (user_id INT NOT NULL, track_id VARCHAR(64) NOT NULL, points INT NOT NULL, premium TINYINT(1) NOT NULL,
                        PRIMARY KEY (user_id, track_id));
                    """);
                connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/213_Campaigns.sql")));
                connection.Execute("""
                    INSERT INTO campaigns (code, name, enabled, starts_at, ends_at) VALUES ('xmas', 'Christmas calendar', 0, '2026-12-01 00:00:00', '2026-12-25 00:00:00'),
                        ('spring', 'Spring', 1, NULL, NULL), ('spring_track', 'Spring games', 1, NULL, NULL);
                    INSERT INTO reward_tracks (id, theme, sort_order, starts_at, ends_at, has_premium, premium_task_points_boost, premium_cost_diamonds, premium_cost_credits, enabled) VALUES
                        ('habboween2026', 'red', 1, NULL, NULL, 1, 1.2, 75, 75, 1),
                        ('xmas', 'blue', 2, '2026-12-01 00:00:00', '2027-01-01 00:00:00', 0, 0, 0, 0, 1),
                        ('summer', 'blue', 3, '2026-06-01 00:00:00.123456', '2026-09-01 00:00:00', 0, 0, 0, 0, 0),
                        ('Odd-Id', 'blue', 4, NULL, NULL, 0, 0, 0, 0, 1),
                        ('backwards', 'blue', 5, '2026-12-31 00:00:00', '2026-12-01 00:00:00', 0, 0, 0, 0, 1),
                        ('spring', 'blue', 6, NULL, NULL, 0, 0, 0, 0, 1),
                        ('xmas-2026', 'blue', 7, NULL, NULL, 0, 0, 0, 0, 1),
                        ('xmas_2026', 'blue', 8, NULL, NULL, 0, 0, 0, 0, 1);
                    INSERT INTO users_reward_tracks (user_id, track_id, points, premium) VALUES (7, 'xmas', 30, 1), (7, 'xmas-2026', 12, 0), (8, 'xmas_2026', 5, 0);
                    """);
                RunMigration(connection);
                RunMigration(connection);

                Assert.Equal([
                    "backwards|backwards|hotel|0|2026-12-31 00:00:00.000000|none",
                    "habboween2026|habboween2026|hotel|1|none|none",
                    "odd_id|Odd-Id|hotel|1|none|none",
                    "spring|Spring|hotel|1|none|none",
                    "spring_track|Spring games|hotel|1|none|none",
                    "spring_track_2|spring|hotel|1|none|none",
                    "summer|summer|hotel|0|2026-06-01 00:00:00.123456|2026-09-01 00:00:00.000000",
                    "xmas|Christmas calendar|hotel|0|2026-12-01 00:00:00.000000|2026-12-25 00:00:00.000000",
                    "xmas_2026|xmas-2026|hotel|1|none|none",
                    "xmas_2026_track|xmas_2026|hotel|1|none|none",
                    "xmas_track|xmas|hotel|1|2026-12-01 00:00:00.000000|2027-01-01 00:00:00.000000",
                ], connection.Query<string>(
                    "SELECT CONCAT_WS('|', code, name, owner, enabled, IFNULL(CAST(starts_at AS CHAR), 'none'), IFNULL(CAST(ends_at AS CHAR), 'none')) FROM campaigns ORDER BY code"));
                Assert.Equal([
                    "Odd-Id|odd_id|4", "backwards|backwards|5", "habboween2026|habboween2026|1", "spring|spring_track_2|6", "summer|summer|3",
                    "xmas|xmas_track|2", "xmas-2026|xmas_2026|7", "xmas_2026|xmas_2026_track|8",
                ], connection.Query<string>(
                    "SELECT CONCAT_WS('|', t.id, c.code, t.sort_order) FROM reward_tracks t JOIN campaigns c ON c.id = t.campaign_id ORDER BY t.id COLLATE utf8mb4_bin"));
                Assert.Equal(("red", 1.2, 75), connection.QuerySingle<(string, double, int)>(
                    "SELECT theme, premium_task_points_boost, premium_cost_diamonds FROM reward_tracks WHERE id = 'habboween2026'"));
                Assert.Equal(["7|xmas|30|1", "7|xmas-2026|12|0", "8|xmas_2026|5|0"], connection.Query<string>(
                    "SELECT CONCAT_WS('|', user_id, track_id, points, premium) FROM users_reward_tracks ORDER BY user_id, track_id COLLATE utf8mb4_bin"));
            }

            Assert.Equal(Columns(server, fresh.Schema), Columns(server, migrated));
            Assert.Equal(Indexes(server, fresh.Schema), Indexes(server, migrated));

            var book = new CampaignBook(await new CampaignStore(new HabbiconDatabaseTests.TestDatabase(connectionString), NullLogger<CampaignStore>.Instance).LoadAll());
            var habboween = book.Find(Code("habboween2026"))!;
            Assert.True(book.IsLive(habboween.Id, Now));
            Assert.Equal(CampaignContent.RewardTrack, habboween.Contents);
            Assert.Equal(CampaignContent.None, book.Find(Code("xmas"))!.Contents);
        }
        finally {
            server.Execute($"DROP DATABASE `{migrated}`");
        }
    }

    [RoomComponentDatabaseFact]
    public void AStopBeforeTheTracksAreLinkedLeavesNoSpareCampaign()
    {
        var stopped = "tracks_stopped_" + Guid.NewGuid().ToString("N");
        using var server = fresh.Server();
        server.Execute($"CREATE DATABASE `{stopped}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");
        var connectionString = new MySqlConnectionStringBuilder(fresh.ConnectionString) { Database = stopped, Pooling = false }.ConnectionString;

        try {
            using (var connection = new MySqlConnection(connectionString)) {
                connection.Open();
                connection.Execute("""
                    CREATE TABLE acl_permissions (`key` VARCHAR(191) PRIMARY KEY, category VARCHAR(64), description VARCHAR(255), is_orphan TINYINT(1));
                    CREATE TABLE role_permissions (role_id INT, permission_key VARCHAR(191), PRIMARY KEY (role_id, permission_key));
                    CREATE TABLE reward_tracks (id VARCHAR(64) PRIMARY KEY, starts_at DATETIME(6), ends_at DATETIME(6), enabled TINYINT(1) NOT NULL DEFAULT 1);
                    INSERT INTO reward_tracks (id) VALUES ('summer');
                    """);
                connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/213_Campaigns.sql")));

                foreach (var statement in SqlScript.Split(File.ReadAllText(HabbiconPacketTests.Repo(Migration)))
                             .TakeWhile(statement => !statement.Contains("UPDATE `reward_tracks`", StringComparison.Ordinal))) {
                    connection.Execute(statement);
                }
            }

            using (var connection = new MySqlConnection(connectionString)) {
                RunMigration(connection);

                Assert.Equal(["summer"], connection.Query<string>("SELECT code FROM campaigns"));
                Assert.Equal("summer", connection.QuerySingle<string>("SELECT c.code FROM reward_tracks t JOIN campaigns c ON c.id = t.campaign_id"));
            }
        }
        finally {
            server.Execute($"DROP DATABASE `{stopped}`");
        }
    }

    // A new hotel imports FreshInstall.sql and then runs every migration again, so the Habboween migration meets the new track shape.
    [SchemaMigrationDatabaseFact]
    public async Task ANewHotelStartsWithEveryTrackOnALiveCampaign()
    {
        var server = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(SchemaMigrationDatabaseFactAttribute.Variable));
        var schema = "tracks_new_hotel_" + Guid.NewGuid().ToString("N");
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
            var book = new CampaignBook(await new CampaignStore(new HabbiconDatabaseTests.TestDatabase(connectionString), NullLogger<CampaignStore>.Instance).LoadAll());
            using var connection = new MySqlConnection(connectionString);

            Assert.Equal(["habboween2026|habboween2026|red|1", "introduction|introduction|blue|0"], connection.Query<string>(
                "SELECT CONCAT_WS('|', t.id, c.code, t.theme, t.sort_order) FROM reward_tracks t JOIN campaigns c ON c.id = t.campaign_id ORDER BY t.id"));
            Assert.True(book.IsLive(book.Find(Code("habboween2026"))!.Id, Now));
            Assert.True(book.IsLive(book.Find(Code("introduction"))!.Id, Now));
            Assert.Equal(17, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM reward_track_tasks WHERE track_id = 'habboween2026'"));
        }
        finally {
            root.Execute($"DROP DATABASE `{schema}`");
        }
    }

    /// <summary>Runs migration 214 statement by statement, the way the migrator does.</summary>
    public static void RunMigration(MySqlConnection connection)
    {
        if (connection.State != System.Data.ConnectionState.Open) {
            connection.Open();
        }

        foreach (var statement in SqlScript.Split(File.ReadAllText(HabbiconPacketTests.Repo(Migration)))) {
            connection.Execute(statement);
        }
    }

    private static string[] Columns(MySqlConnection server, string schema) => server.Query<string>(
        "SELECT CONCAT_WS('|', COLUMN_NAME, ORDINAL_POSITION, COLUMN_TYPE, IS_NULLABLE, IFNULL(COLUMN_DEFAULT, 'none'), EXTRA, COLUMN_KEY) " +
        "FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = @schema AND TABLE_NAME = 'reward_tracks' ORDER BY ORDINAL_POSITION",
        new { schema }).ToArray();

    private static string[] Indexes(MySqlConnection server, string schema) => server.Query<string>(
        "SELECT CONCAT_WS('|', INDEX_NAME, SEQ_IN_INDEX, COLUMN_NAME, NON_UNIQUE) FROM information_schema.STATISTICS " +
        "WHERE TABLE_SCHEMA = @schema AND TABLE_NAME = 'reward_tracks' ORDER BY INDEX_NAME, SEQ_IN_INDEX",
        new { schema }).ToArray();

    private static CampaignCode Code(string text) => CampaignCode.TryParse(text, out var code) ? code : throw new ArgumentException(text);
}
