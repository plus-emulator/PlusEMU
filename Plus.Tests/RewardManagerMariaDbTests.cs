using System.Data;
using System.Reflection;
using Dapper;
using MySqlConnector;
using Plus.Communication.Packets.Outgoing;
using Plus.Database;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Rewards;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

public sealed class RewardManagerMariaDbTests
{
    [FoundationRuntimeDatabaseFact]
    public Task LoginPayoutCommitsWithItsClaim() => FoundationRuntimeDatabase.Run(async (database, connection) =>
    {
        connection.Execute("INSERT INTO users (id, username, credits) VALUES (7, 'player', 10)");
        var user = new Habbo { Id = 7, Credits = 10 };
        var (client, sent) = HabbiconTestSupport.Client(user);
        var manager = new RewardManager(database, Proxy<IBadgeManager>(), TimeProvider.System);

        foreach (var (type, currency) in new[] { ("credits", -1), ("duckets", 0), ("diamonds", 5) }) {
            connection.Execute("""
                INSERT INTO server_rewards (reward_start, reward_end, reward_type, reward_data, message)
                VALUES ('2020-01-01', '2099-01-01', @type, '5', 'Welcome')
                """, new { type });
            await manager.Start();
            sent.Clear();
            var write = currency < 0 ? "UPDATE ON users" : "INSERT ON user_currencies";
            connection.Execute($"CREATE TRIGGER refuse BEFORE {write} FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='refused'");
            var claims = connection.QuerySingle<int>("SELECT COUNT(*) FROM server_reward_logs");

            Assert.Throws<MySqlException>(() => manager.CheckRewards(client));
            Assert.Equal(claims, connection.QuerySingle<int>("SELECT COUNT(*) FROM server_reward_logs"));
            Assert.Equal(currency < 0 ? 10 : 0, currency < 0 ? user.Credits : user.Currencies[currency]);
            Assert.Empty(sent);

            connection.Execute("DROP TRIGGER refuse");
            manager.CheckRewards(client);
            manager.CheckRewards(client);
            Assert.Equal(claims + 1, connection.QuerySingle<int>("SELECT COUNT(*) FROM server_reward_logs"));
            Assert.Equal(15, connection.QuerySingle<int>("SELECT credits FROM users WHERE id=7"));
            Assert.Equal(15, user.Credits);

            if (currency >= 0) {
                Assert.Equal(5, UserCurrencyStore.Get(connection, 7, currency));
                Assert.Equal(5, user.Currencies[currency]);
            }

            var balance = currency < 0 ? ServerPacketHeader.CreditBalanceComposer : ServerPacketHeader.HabboActivityPointNotificationComposer;
            Assert.Equal([balance, ServerPacketHeader.BroadcastMessageAlertComposer], sent.Select(packet => packet.Header));
        }
    });

    [FoundationRuntimeDatabaseFact]
    public Task AFullWalletLeavesLoginRewardsUnclaimedAndLoginContinues() => FoundationRuntimeDatabase.Run(async (database, connection) =>
    {
        connection.Execute("""
            INSERT INTO users (id, username, credits) VALUES (7, 'player', 2147483647);
            INSERT INTO server_rewards (reward_start, reward_end, reward_type, reward_data, message)
            VALUES ('2020-01-01', '2099-01-01', 'credits', '1', ''),
                   ('2020-01-01', '2099-01-01', 'duckets', '1', ''),
                   ('2020-01-01', '2099-01-01', 'diamonds', '5', '');
            """);
        var user = new Habbo { Id = 7, Credits = int.MaxValue, Duckets = int.MaxValue };
        var (client, sent) = HabbiconTestSupport.Client(user);
        var manager = new RewardManager(database, Proxy<IBadgeManager>(), TimeProvider.System);
        await manager.Start();

        manager.CheckRewards(client);

        Assert.Equal((int.MaxValue, int.MaxValue, 5), (user.Credits, user.Duckets, user.Diamonds));
        Assert.Equal(1, connection.QuerySingle<int>("SELECT COUNT(*) FROM server_reward_logs"));
        Assert.Equal(ServerPacketHeader.HabboActivityPointNotificationComposer, Assert.Single(sent).Header);
    });

    [FoundationRuntimeDatabaseFact]
    public Task LoginBadgeWaitsForItsClaim() => FoundationRuntimeDatabase.Run(async (database, connection) =>
    {
        connection.Execute("""
            INSERT INTO users (id, username) VALUES (7, 'player');
            INSERT INTO badge_definitions (code) VALUES ('WELCOME7');
            INSERT INTO server_rewards (reward_start, reward_end, reward_type, reward_data, message)
            VALUES ('2020-01-01', '2099-01-01', 'badge', 'WELCOME7', 'Welcome');
            """);
        var user = new Habbo { Id = 7, Inventory = new() };
        var (client, sent) = HabbiconTestSupport.Client(user);
        user.Client = client;
        var badges = new BadgeManager(database, TestGameClientManager.Empty, TestLogging.For<BadgeManager>());
        await badges.Init();
        var manager = new RewardManager(database, badges, TimeProvider.System);
        await manager.Start();

        foreach (var table in new[] { "server_reward_logs", "user_badges" }) {
            connection.Execute($"CREATE TRIGGER refuse BEFORE INSERT ON {table} FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='refused'");
            Assert.Throws<MySqlException>(() => manager.CheckRewards(client));
            Assert.Empty(connection.Query<string>("SELECT badge_id FROM user_badges WHERE user_id=7"));
            Assert.Equal(0, connection.QuerySingle<int>("SELECT COUNT(*) FROM server_reward_logs"));
            Assert.False(user.Inventory.Badges.HasBadge("WELCOME7"));
            Assert.Empty(sent);
            connection.Execute("DROP TRIGGER refuse");
        }

        manager.CheckRewards(client);
        Assert.Equal("WELCOME7", connection.QuerySingle<string>("SELECT badge_id FROM user_badges WHERE user_id=7"));
        Assert.True(user.Inventory.Badges.HasBadge("WELCOME7"));
        Assert.Equal(1, connection.QuerySingle<int>("SELECT COUNT(*) FROM server_reward_logs"));
        Assert.Equal([ServerPacketHeader.BadgesComposer, ServerPacketHeader.HabboUserBadgesComposer,
            ServerPacketHeader.FurniListNotificationComposer, ServerPacketHeader.BroadcastMessageAlertComposer], sent.Select(packet => packet.Header));

        sent.Clear();
        connection.Execute("""
            INSERT INTO server_rewards (reward_start, reward_end, reward_type, reward_data, message)
            VALUES ('2020-01-01', '2099-01-01', 'badge', 'welcome7', '');
            """);
        await manager.Start();
        manager.CheckRewards(client);
        Assert.Equal(2, connection.QuerySingle<int>("SELECT COUNT(*) FROM server_reward_logs"));
        Assert.Equal("WELCOME7", connection.QuerySingle<string>("SELECT badge_id FROM user_badges WHERE user_id=7"));
        Assert.Empty(sent);
    });

    [FoundationRuntimeDatabaseFact]
    public Task OverlappingLoginsGiveTheSameRewardOnlyOnce() => FoundationRuntimeDatabase.Run(async (database, connection) =>
    {
        connection.Execute("""
            INSERT INTO users (id, username) VALUES (7, 'player');
            INSERT INTO server_rewards (reward_start, reward_end, reward_type, reward_data, message)
            VALUES ('2039-01-01', '2041-01-01', 'badge', 'LOGIN', '')
            """);
        using var storing = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var grants = 0;
        var badges = CatalogSnapshotTestSupport.Proxy<IBadgeManager>((method, _) =>
        {
            if (method == nameof(IBadgeManager.StoreBadge)) {
                storing.Set();
                Assert.True(release.Wait(TimeSpan.FromSeconds(10)));

                return "LOGIN";
            }

            Assert.Equal(nameof(IBadgeManager.PublishBadge), method);
            Interlocked.Increment(ref grants);

            return null;
        });
        var manager = new RewardManager(database, badges, new FixedTimeProvider(new DateTimeOffset(2040, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        await manager.Start();

        void Login() => manager.CheckRewards(HabbiconTestSupport.Client(new Habbo { Id = 7, Inventory = new() }).Client);

        var first = Task.Run(Login);
        Assert.True(storing.Wait(TimeSpan.FromSeconds(10)));
        await manager.Start();
        var second = Task.Run(Login);
        release.Set();
        await Task.WhenAll(first, second);
        Assert.Equal(1, grants);
    });

    [FoundationRuntimeDatabaseFact]
    public Task AClosedWalletLeavesTheRewardForTheCurrentLogin() => FoundationRuntimeDatabase.Run(async (database, connection) =>
    {
        connection.Execute("""
            INSERT INTO users (id, username) VALUES (7, 'player');
            INSERT INTO server_rewards (reward_start, reward_end, reward_type, reward_data, message)
            VALUES ('2039-01-01', '2041-01-01', 'credits', '5', '')
            """);
        var manager = new RewardManager(database, Proxy<IBadgeManager>(), new FixedTimeProvider(new DateTimeOffset(2040, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        await manager.Start();
        var current = new Habbo { Id = 7 };
        manager.CheckRewards(HabbiconTestSupport.Client(new Habbo { Id = 7, CurrencyPersistenceUncertain = true }).Client);
        manager.CheckRewards(HabbiconTestSupport.Client(current).Client);
        Assert.Equal(5, current.Credits);
    });

    [FoundationRuntimeDatabaseFact]
    public Task InactiveRewardsNeedNoDatabaseAtLogin() => FoundationRuntimeDatabase.Run(async (database, connection) =>
    {
        connection.Execute("""
            INSERT INTO server_rewards (reward_start, reward_end, reward_type, reward_data, message)
            VALUES ('2038-01-01', '2039-01-01', 'credits', '5', ''), ('2041-01-01', '2042-01-01', 'credits', '5', '')
            """);
        var manager = new RewardManager(database, Proxy<IBadgeManager>(), new FixedTimeProvider(new DateTimeOffset(2040, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        await manager.Start();
        Assert.IsType<HabbiconDatabaseTests.TestDatabase>(database).BeforeConnection = () => Assert.Fail("No rewards are active.");

        manager.CheckRewards(HabbiconTestSupport.Client(new Habbo { Id = 7 }).Client);
    });

    [FoundationRuntimeDatabaseFact]
    public Task ReloadHonorsRemovedClaims() => FoundationRuntimeDatabase.Run(async (database, connection) =>
    {
        connection.Execute("""
            INSERT INTO users (id, username) VALUES (7, 'player');
            INSERT INTO server_rewards (id, reward_start, reward_end, reward_type, reward_data, message)
            VALUES (1, '2039-01-01', '2041-01-01', 'credits', '5', '');
            INSERT INTO server_reward_logs (user_id, reward_id) VALUES (7, 1)
            """);
        var manager = new RewardManager(database, Proxy<IBadgeManager>(), new FixedTimeProvider(new DateTimeOffset(2040, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        var (client, _) = HabbiconTestSupport.Client(new Habbo { Id = 7 });
        await manager.Start();
        connection.Execute("CREATE TRIGGER reject_repeat BEFORE INSERT ON server_reward_logs FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='already claimed'");
        manager.CheckRewards(client);
        Assert.Equal(0, client.GetHabbo().Credits);
        connection.Execute("DROP TRIGGER reject_repeat");

        connection.Execute("DELETE FROM server_reward_logs WHERE user_id = 7 AND reward_id = 1");
        await manager.Start();
        manager.CheckRewards(client);
        Assert.Equal(5, client.GetHabbo().Credits);
    });

    [RoomComponentDatabaseFact]
    public async Task LoadsDateTime6AndAppliesExactBoundaryUsingCapturedUtcClock()
    {
        var connectionString = Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!;
        var schema = "task_refactor_tests_rewards_" + Guid.NewGuid().ToString("N");
        using var server = new MySqlConnection(connectionString);
        server.Execute($"CREATE DATABASE `{schema}`");

        try {
            var database = new RawDatabase(new MySqlConnectionStringBuilder(connectionString) { Database = schema, AllowZeroDateTime = true, ConvertZeroDateTime = true }.ConnectionString);
            var boundary = new DateTimeOffset(2040, 1, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(1234560);

            using (var connection = database.Connection()) {
                connection.Execute("CREATE TABLE users (id INT PRIMARY KEY, credits INT); INSERT INTO users VALUES (7,10)");
                connection.Execute("CREATE TABLE server_rewards(id INT PRIMARY KEY,reward_start DECIMAL(20,6) NULL,reward_end DECIMAL(20,6) NULL,reward_type VARCHAR(20) NOT NULL,reward_data VARCHAR(255) NOT NULL,message VARCHAR(255) NOT NULL,enabled BOOL NOT NULL)");
                connection.Execute("CREATE TABLE server_reward_logs(user_id INT NOT NULL,reward_id INT NOT NULL)");
                var epoch = boundary.ToUnixTimeSeconds() + boundary.Millisecond / 1000m + boundary.Microsecond / 1_000_000m;
                connection.Execute("INSERT INTO server_rewards VALUES(1,@epoch,@epoch,'credits','5','boundary',TRUE),(2,NULL,@epoch,'credits','99','missing',TRUE)", new { epoch });
                connection.Execute(File.ReadAllText(MigrationPath()));
            }

            var manager = new RewardManager(database, Proxy<IBadgeManager>(), new FixedTimeProvider(boundary));
            await manager.Start();
            var (client, _) = HabbiconTestSupport.Client(new Habbo { Id = 7, Credits = 10 });

            manager.CheckRewards(client);

            Assert.Equal(15, client.GetHabbo().Credits);
            using var verify = database.Connection();
            Assert.Equal(1, verify.ExecuteScalar<int>("SELECT COUNT(*) FROM server_reward_logs WHERE user_id=7 AND reward_id=1"));
            Assert.Equal(0, verify.ExecuteScalar<int>("SELECT COUNT(*) FROM server_reward_logs WHERE user_id=7 AND reward_id=2"));
        }
        finally {
            server.Execute($"DROP DATABASE `{schema}`");
        }
    }

    private static string MigrationPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory != null) {
            var candidate = Path.Combine(directory.FullName, "Database", "Migrations", "27_UseUtcRewardTimes.sql");

            if (File.Exists(candidate)) {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException("Could not find reward schedule migration.");
    }

    private static T Proxy<T>() where T : class => DispatchProxy.Create<T, EmptyProxy>();
    public class EmptyProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.ReturnType == typeof(Task) ? Task.CompletedTask : null;
    }
    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
    private sealed class RawDatabase(string connectionString) : IDatabase
    {
        public IDbConnection Connection() => new MySqlConnection(connectionString);
        public bool IsConnected() => true;
    }
}
