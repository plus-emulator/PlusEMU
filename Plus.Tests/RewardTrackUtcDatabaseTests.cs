using System.Reflection;
using Dapper;
using MySqlConnector;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Quests;
using Plus.Database;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Users;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.Plugin;
using Xunit;

namespace Plus.Tests;

public class RewardTrackUtcDatabaseTests
{
    [RewardTrackUtcDatabaseFact]
    public async Task LoadUserKeepsProgressAndClaimsEvenWithoutAPointsRow()
    {
        await WithSchema(async connectionString =>
        {
            using var connection = new MySqlConnection(connectionString);
            await connection.ExecuteAsync("""
                CREATE TABLE users_reward_tracks (user_id INT, track_id VARCHAR(64), points INT, premium TINYINT);
                CREATE TABLE users_reward_track_tasks (user_id INT, track_id VARCHAR(64), task_id VARCHAR(64), progress_count INT);
                CREATE TABLE users_reward_track_prizes (user_id INT, track_id VARCHAR(64), prize_id VARCHAR(64));
                INSERT INTO users_reward_tracks VALUES (1,'a',12,1), (2,'a',80,0);
                INSERT INTO users_reward_track_tasks VALUES (1,'b','visit',7), (2,'b','visit',23);
                INSERT INTO users_reward_track_prizes VALUES (1,'c','first'), (2,'c','second')
                """);

            var states = RewardTrackStore.LoadUser(connection, 1);
            Assert.Equal(3, states.Count);
            Assert.True(states["a"].Premium);
            Assert.Equal(12, states["a"].Points);
            Assert.Equal(7, states["b"].ProgressOf("visit"));
            Assert.Equal(7, states["b"].PeakOf("visit"));
            Assert.True(states["c"].IsClaimed("first"));
            Assert.False(states["c"].IsClaimed("second"));
            Assert.Empty(RewardTrackStore.LoadUser(connection, 3));
        });
    }

    [RewardTrackUtcDatabaseFact]
    public async Task MigratedWindowsMoveToTheTrackCampaignsWithExactBounds()
    {
        await WithSchema(async connectionString =>
        {
            using (var connection = new MySqlConnection(connectionString)) {
                connection.Open();
                connection.Execute("CREATE TABLE badge_definitions (code VARCHAR(64) PRIMARY KEY, required_right VARCHAR(64) NOT NULL DEFAULT '') ENGINE=InnoDB");
                connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Resources/SQLs/Updates/15_IntroductionRewardTrack.sql")));
                connection.Execute("INSERT INTO reward_tracks (id, theme, sort_order, starts_at, ends_at, has_premium, enabled) VALUES ('early', 'blue', 1, 1700000000, 2147483647, 0, 1), ('late', 'blue', 2, 1700001000, 0, 0, 1), ('neg', 'blue', 3, -5, 0, 0, 1)");
                connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/35_UseUtcRewardTrackTimes.sql")));
                MigrateToCampaigns(connection);
            }

            var database = new HabbiconDatabaseTests.TestDatabase(connectionString);
            var campaigns = await Schedule(database, FixedTimeProvider.Epoch);
            var manager = new RewardTrackManager(NullLogger<RewardTrackManager>.Instance, database, NoBadges(), new FixedTimeProvider(FixedTimeProvider.Epoch), campaigns);
            await manager.Start();
            var tracks = Loaded(manager).ToDictionary(track => track.Id);
            var book = campaigns.Book;

            var start = new DateTimeOffset(2023, 11, 14, 22, 13, 20, TimeSpan.Zero);
            var end = new DateTimeOffset(2038, 1, 19, 3, 14, 7, TimeSpan.Zero);
            Assert.Equal(new CampaignWindow(true, null, null), book.Find(tracks["introduction"].CampaignId)!.Window);
            Assert.Equal(new CampaignWindow(true, start, end), book.Find(tracks["early"].CampaignId)!.Window);
            Assert.Equal(new CampaignWindow(true, null, null), book.Find(tracks["neg"].CampaignId)!.Window);
            Assert.Equal("early", book.Find(tracks["early"].CampaignId)!.Code.Value);

            Assert.False(book.IsLive(tracks["early"].CampaignId, start.AddTicks(-1)));
            Assert.True(book.IsLive(tracks["early"].CampaignId, start));
            Assert.True(book.IsLive(tracks["early"].CampaignId, end.AddTicks(-1)));
            Assert.False(book.IsLive(tracks["early"].CampaignId, end));
        });
    }

    [RewardTrackUtcDatabaseFact]
    public async Task ClaimStampsTheCapturedInstantAndRollsBackWhenTheWriteFails()
    {
        await WithSchema(async connectionString =>
        {
            using (var connection = new MySqlConnection(connectionString)) {
                connection.Open();
                connection.Execute("CREATE TABLE badge_definitions (code VARCHAR(64) PRIMARY KEY, required_right VARCHAR(64) NOT NULL DEFAULT '') ENGINE=InnoDB");
                connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Resources/SQLs/Updates/15_IntroductionRewardTrack.sql")));
                connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/35_UseUtcRewardTrackTimes.sql")));
                MigrateToCampaigns(connection);
                connection.Execute("INSERT INTO campaigns (code, name, enabled) VALUES ('open', 'Open', 1)");
                connection.Execute("INSERT INTO reward_tracks (id, campaign_id, theme, sort_order, has_premium) VALUES ('open', LAST_INSERT_ID(), 'blue', 4, 0)");
                connection.Execute("INSERT INTO reward_track_prizes (track_id, id, required_points, product_item_type_id, reward_type, extra_params, reward_amount, premium, sort_order) VALUES ('open', 'coins', 10, 8, '0', '', 3, 0, 1)");
                connection.Execute("INSERT INTO users_reward_tracks (user_id, track_id, points, premium) VALUES (7, 'open', 60, 0)");
            }

            var captured = new DateTimeOffset(2040, 1, 2, 3, 4, 5, TimeSpan.Zero).AddTicks(1_234_560);
            var database = new HabbiconDatabaseTests.TestDatabase(connectionString);
            var manager = new RewardTrackManager(NullLogger<RewardTrackManager>.Instance, database, NoBadges(), new FixedTimeProvider(captured), await Schedule(database, captured));
            await manager.Start();
            var habbo = new Habbo { Id = 7, Username = "claimer" };
            var (client, sent) = HabbiconTestSupport.Client(habbo);

            // The currency tables are absent, so the duckets credit fails and the claim row must roll back with it.
            await manager.Claim(client, "open", "coins");

            using (var connection = new MySqlConnection(connectionString)) {
                connection.Open();
                Assert.Equal(0, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM users_reward_track_prizes WHERE prize_id = 'coins'"));
                connection.Execute("CREATE TABLE users (id INT PRIMARY KEY, credits INT NOT NULL DEFAULT 0); " +
                    "CREATE TABLE user_currencies (user_id INT NOT NULL, type INT NOT NULL, amount INT NOT NULL DEFAULT 0, PRIMARY KEY (user_id, type))");
                connection.Execute("INSERT INTO users (id) VALUES (7)");
            }

            sent.Clear();
            await manager.Claim(client, "open", "coins");

            using var verify = new MySqlConnection(connectionString);
            verify.Open();
            Assert.Equal("2040-01-02 03:04:05.123456", verify.ExecuteScalar<string>("SELECT CAST(claimed_at AS CHAR) FROM users_reward_track_prizes WHERE prize_id = 'coins'"));
            Assert.Equal(3, verify.ExecuteScalar<int>("SELECT amount FROM user_currencies WHERE user_id = 7 AND type = 0"));
            Assert.Equal(0, verify.ExecuteScalar<int>("SELECT credits FROM users WHERE id = 7"));
        });
    }

    [RewardTrackUtcDatabaseFact]
    public async Task NothingIsPaidOrSoldAfterTheCampaignRowIsDisabled()
    {
        await WithSchema(async connectionString =>
        {
            using (var connection = new MySqlConnection(connectionString)) {
                connection.Open();
                connection.Execute("CREATE TABLE badge_definitions (code VARCHAR(64) PRIMARY KEY, required_right VARCHAR(64) NOT NULL DEFAULT '') ENGINE=InnoDB");
                connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Resources/SQLs/Updates/15_IntroductionRewardTrack.sql")));
                connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/35_UseUtcRewardTrackTimes.sql")));
                MigrateToCampaigns(connection);
                connection.Execute("CREATE TABLE users (id INT PRIMARY KEY, credits INT NOT NULL DEFAULT 0); INSERT INTO users (id, credits) VALUES (7, 100); " +
                    "CREATE TABLE user_currencies (user_id INT NOT NULL, type INT NOT NULL, amount INT NOT NULL DEFAULT 0, PRIMARY KEY (user_id, type))");
                connection.Execute("INSERT INTO reward_track_prizes (track_id, id, required_points, product_item_type_id, reward_type, extra_params, reward_amount, premium, sort_order) VALUES ('introduction', 'coins', 10, 8, '0', '', 3, 0, 99)");
                connection.Execute("INSERT INTO users_reward_tracks (user_id, track_id, points, premium) VALUES (7, 'introduction', 60, 0)");
            }

            var database = new HabbiconDatabaseTests.TestDatabase(connectionString);
            var manager = new RewardTrackManager(NullLogger<RewardTrackManager>.Instance, database, NoBadges(), new FixedTimeProvider(FixedTimeProvider.Epoch),
                await Schedule(database, FixedTimeProvider.Epoch));
            await manager.Start();
            var (client, sent) = HabbiconTestSupport.Client(new Habbo { Id = 7, Username = "claimer", Credits = 100 });

            using (var connection = new MySqlConnection(connectionString)) {
                connection.Execute("UPDATE campaigns SET enabled = 0 WHERE code = 'introduction'");
            }

            await manager.Claim(client, "introduction", "coins");
            manager.PurchasePremium(client, "introduction");

            Assert.Equal(RewardTrackResults.Unknown, Result(sent, ServerPacketHeader.RewardTrackClaimResultComposer, 4));
            Assert.Equal(RewardTrackResults.Unknown, Result(sent, ServerPacketHeader.RewardTrackPremiumPurchaseResultComposer, 8));
            using var verify = new MySqlConnection(connectionString);
            verify.Open();
            Assert.Equal(0, verify.ExecuteScalar<int>("SELECT COUNT(*) FROM users_reward_track_prizes"));
            Assert.Equal(0, verify.ExecuteScalar<int>("SELECT COUNT(*) FROM user_currencies"));
            Assert.Equal((100, false), verify.QuerySingle<(int, bool)>(
                "SELECT u.credits, t.premium FROM users u JOIN users_reward_tracks t ON t.user_id = u.id WHERE u.id = 7 AND t.track_id = 'introduction'"));

            verify.Execute("UPDATE campaigns SET enabled = 1 WHERE code = 'introduction'");
            manager.PurchasePremium(client, "introduction");

            Assert.Equal(RewardTrackResults.Ok, Result(sent, ServerPacketHeader.RewardTrackPremiumPurchaseResultComposer, 8));
            Assert.Equal(75, verify.ExecuteScalar<int>("SELECT credits FROM users WHERE id = 7"));
        });
    }

    [RewardTrackUtcDatabaseFact]
    public async Task PristineDefinitionsUseNullableUtcWindowsAndNullIntroductionBounds()
    {
        await WithSchema(async connectionString =>
        {
            var dump = File.ReadAllText(HabbiconPacketTests.Repo("Resources/SQLs/Original Database.sql"));
            using var connection = new MySqlConnection(connectionString);
            connection.Open();
            connection.Execute(Statement(dump, "CREATE TABLE IF NOT EXISTS reward_tracks ("));
            connection.Execute(Statement(dump, "CREATE TABLE IF NOT EXISTS users_reward_track_prizes ("));
            connection.Execute(Statement(dump, "INSERT IGNORE INTO reward_tracks"));

            Assert.Equal("NULL", connection.ExecuteScalar<string>("SELECT IFNULL(CAST(starts_at AS CHAR), 'NULL') FROM reward_tracks WHERE id = 'introduction'"));
            Assert.Equal("NULL", connection.ExecuteScalar<string>("SELECT IFNULL(CAST(ends_at AS CHAR), 'NULL') FROM reward_tracks WHERE id = 'introduction'"));

            foreach (var (table, column) in new[] { ("reward_tracks", "starts_at"), ("reward_tracks", "ends_at"), ("users_reward_track_prizes", "claimed_at") }) {
                var row = connection.QuerySingle<(string Type, string Nullable, string? Default, int Precision)>(
                    "SELECT DATA_TYPE, IS_NULLABLE, COLUMN_DEFAULT, DATETIME_PRECISION FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @table AND COLUMN_NAME = @column",
                    new { table, column });
                Assert.Equal(("datetime", "YES", "NULL", 6), row);
            }
        });
    }

    /// <summary>The result code of the last packet with this header, read from its end.</summary>
    private static RewardTrackResults Result(List<(uint Header, byte[] Payload)> sent, uint header, int fromEnd)
    {
        var payload = sent.Last(packet => packet.Header == header).Payload;

        return (RewardTrackResults)System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(payload.Length - fromEnd));
    }

    private static void MigrateToCampaigns(MySqlConnection connection)
    {
        connection.Execute("CREATE TABLE acl_permissions (`key` VARCHAR(191) PRIMARY KEY, category VARCHAR(64) NOT NULL, description VARCHAR(255) NOT NULL DEFAULT '', is_orphan TINYINT(1) NOT NULL DEFAULT 0); " +
            "CREATE TABLE role_permissions (role_id INT NOT NULL, permission_key VARCHAR(191) NOT NULL, PRIMARY KEY (role_id, permission_key)); " +
            "CREATE TABLE quests (id INT UNSIGNED PRIMARY KEY, campaign_id INT NULL)");
        connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/213_Campaigns.sql")));
        RewardTrackCampaignDatabaseTests.RunMigration(connection);
    }

    private static async Task<Plus.HabboHotel.Campaigns.Campaigns> Schedule(IDatabase database, DateTimeOffset now)
    {
        var campaigns = new Plus.HabboHotel.Campaigns.Campaigns(new CampaignStore(database, NullLogger<CampaignStore>.Instance), [], new FixedTimeProvider(now), NullLogger<Plus.HabboHotel.Campaigns.Campaigns>.Instance);
        await campaigns.Start();

        return campaigns;
    }

    private static string Statement(string dump, string opening)
    {
        var start = dump.IndexOf(opening, StringComparison.Ordinal);

        if (start < 0) {
            throw new InvalidOperationException($"Pristine dump has no statement starting {opening}.");
        }

        return dump[start..(dump.IndexOf(';', start) + 1)];
    }

    private static IReadOnlyList<RewardTrack> Loaded(RewardTrackManager manager) =>
        (List<RewardTrack>)typeof(RewardTrackManager).GetField("_tracks", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(manager)!;

    private static IBadgeManager NoBadges() =>
        CatalogSnapshotTestSupport.Proxy<IBadgeManager>((method, _) => throw new NotSupportedException(method));

    private static async Task WithSchema(Func<string, Task> body)
    {
        var server = Environment.GetEnvironmentVariable("PLUS_REWARD_TRACK_TEST_CONNECTION_STRING")!;
        var schema = "task_reward_track_tests_" + Guid.NewGuid().ToString("N")[..12];
        var options = new MySqlConnectionStringBuilder(server) { Database = schema, AllowZeroDateTime = true, ConvertZeroDateTime = true };

        using (var admin = new MySqlConnection(server)) {
            admin.Open();
            admin.Execute($"CREATE DATABASE `{schema}`");
        }

        try {
            await body(options.ConnectionString);
        }
        finally {
            using var admin = new MySqlConnection(server);
            admin.Open();
            admin.Execute($"DROP DATABASE IF EXISTS `{schema}`");
        }
    }
}

public sealed class RewardTrackUtcDatabaseFactAttribute : Xunit.FactAttribute
{
    public RewardTrackUtcDatabaseFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PLUS_REWARD_TRACK_TEST_CONNECTION_STRING"))) {
            Skip = "Set PLUS_REWARD_TRACK_TEST_CONNECTION_STRING to a server that can create and drop disposable task_reward_track_tests_ schemas.";
        }
    }
}
