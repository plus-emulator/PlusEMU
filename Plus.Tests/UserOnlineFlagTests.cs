using Microsoft.Extensions.Time.Testing;
using Plus.Core.Settings;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.Users.Process;
using System.Text.RegularExpressions;
using Dapper;
using MySqlConnector;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.UserData;
using Xunit;

namespace Plus.Tests;

// users.online is set when an SSO login registers its session and cleared by that session's logout, never by a replaced one.
public sealed class UserOnlineFlagTests
{
    private const int UserId = 7;

    [RoomComponentDatabaseFact]
    public void AnUncertainWalletNeverOverwritesCommittedCurrencyOnLogout()
    {
        InSchema((connection, database) =>
        {
            connection.Execute("UPDATE users SET credits=900 WHERE id=7; INSERT INTO user_currencies(user_id,type,amount) VALUES(7,0,40)");
            var clients = new SharedTestClients();
            var (habbo, _) = Session(clients);
            habbo.Credits = 1000;
            habbo.Duckets = 999;
            habbo.CurrencyPersistenceUncertain = true;
            new UserPersistenceService(database, TimeProvider.System, clients).Save(habbo);
            Assert.Equal(900, connection.QuerySingle<int>("SELECT credits FROM users WHERE id=7"));
            Assert.Equal(40, connection.QuerySingle<int>("SELECT amount FROM user_currencies WHERE user_id=7 AND type=0"));
        });
    }

    [Fact]
    public async Task ASuccessfulLoginMarksItsRegisteredSessionOnline()
    {
        var clients = new SharedTestClients();
        var marked = new List<(GameClient, int, bool)>();
        var persistence = CatalogSnapshotTestSupport.Proxy<IUserPersistenceService>((_, args) =>
        {
            var session = (GameClient)args[0]!;
            marked.Add((session, (int)args[1]!, ReferenceEquals(clients.GetClientByUserId(UserId), session)));

            return null;
        });
        var (session, _) = HabbiconTestSupport.Client(null!);

        Assert.Null(await Login(clients, persistence, _ => { }).AuthenticateUsingSSO(session, "ticket-for-user-seven"));
        Assert.Equal([(session, UserId, true)], marked);
    }

    [Fact]
    public async Task ALoginWhoseConnectionClosesBeforeRegisteringNeverMarksOnline()
    {
        var clients = new SharedTestClients();
        var persistence = CatalogSnapshotTestSupport.Proxy<IUserPersistenceService>((name, _) => throw new InvalidOperationException(name));
        var (session, _) = HabbiconTestSupport.Client(null!);

        Assert.Equal(AuthenticationError.SessionClosed,
            await Login(clients, persistence, _ => session.Disconnect()).AuthenticateUsingSSO(session, "ticket-for-user-seven"));
        Assert.Null(clients.GetClientByUserId(UserId));
    }

    [RoomComponentDatabaseFact]
    public void TheSessionsOwnLogoutClearsTheFlagAndStampsLastOnline()
    {
        InSchema((connection, database) =>
        {
            var clients = new SharedTestClients();
            var persistence = new UserPersistenceService(database, TimeProvider.System, clients);
            var (habbo, session) = Session(clients);

            persistence.MarkOnline(session, UserId);
            Assert.Equal((true, false), State(connection));

            persistence.Save(habbo);
            Assert.Equal((false, true), State(connection));
        });
    }

    [RoomComponentDatabaseFact]
    public void AClosedOrReplacedSessionIsNeverMarkedOnline()
    {
        InSchema((connection, database) =>
        {
            var clients = new SharedTestClients();
            var persistence = new UserPersistenceService(database, TimeProvider.System, clients);
            var (_, closed) = Session(clients);
            closed.Disconnect();
            persistence.MarkOnline(closed, UserId);
            Assert.False(State(connection).Online);

            var (_, replaced) = Session(clients);
            Session(clients);
            persistence.MarkOnline(replaced, UserId);
            Assert.False(State(connection).Online);
        });
    }

    [RoomComponentDatabaseFact]
    public void AReplacedSessionsLogoutLeavesTheNewLoginOnline()
    {
        InSchema((connection, database) =>
        {
            var clients = new SharedTestClients();
            var persistence = new UserPersistenceService(database, TimeProvider.System, clients);
            var (first, firstSession) = Session(clients);
            persistence.MarkOnline(firstSession, UserId);

            // The second login registers before the first session's off-thread logout saves.
            var (second, secondSession) = Session(clients);
            persistence.MarkOnline(secondSession, UserId);
            persistence.Save(first);
            Assert.True(State(connection).Online);

            persistence.Save(second);
            Assert.False(State(connection).Online);
        });
    }

    [RoomComponentDatabaseFact]
    public async Task AReloginRacingTheOldLogoutAlwaysEndsOnline()
    {
        await InSchemaAsync(async (connection, database) =>
        {
            GameClient? registered = null;
            var persistence = new UserPersistenceService(database, TimeProvider.System, new TestGameClientManager(_ => Volatile.Read(ref registered)));

            for (var i = 0; i < 25; i++) {
                var (old, oldSession) = Session(new SharedTestClients());
                Volatile.Write(ref registered, oldSession);
                persistence.MarkOnline(oldSession, UserId);
                oldSession.Disconnect();
                var (next, _) = HabbiconTestSupport.Client(null!);
                var logout = Task.Run(() => persistence.Save(old));
                var login = Task.Run(() =>
                {
                    Volatile.Write(ref registered, next);
                    persistence.MarkOnline(next, UserId);
                });
                await Task.WhenAll(logout, login);

                Assert.True(State(connection).Online);
            }
        });
    }

    [RoomComponentDatabaseFact]
    public void RegularSavesKeepThePlayerOnlineAndCountEachSecondOnce()
    {
        InSchema((connection, database) =>
        {
            connection.Execute("CREATE TABLE rooms (id INT PRIMARY KEY); INSERT INTO rooms VALUES (42); UPDATE user_statistics SET onlineTime=40 WHERE id=7");
            var clients = new SharedTestClients();
            var clock = new FakeTimeProvider();
            var (player, session) = Session(clients);
            player.HabboStats!.OnlineTime = 40;
            player.HabboStats.RoomVisits = 8;
            player.HomeRoom = 42;
            player.Duckets = 23;
            player.Achievements["walk"] = new("walk", 0, 17) { ProgressUnsaved = true };
            using var process = StartSaving(player, clock, clients, database);

            for (var minute = 1; minute <= 9; minute++) {
                player.Credits = minute;
                clock.Advance(TimeSpan.FromMinutes(1));

                if (minute % 3 == 0) {
                    var (credits, seconds) = connection.QuerySingle<(int, long)>(
                        "SELECT credits, onlineTime FROM users JOIN user_statistics USING(id) WHERE id=7");
                    Assert.InRange(credits, minute - 2, minute);
                    Assert.Equal(40 + credits * 60, seconds);
                    Assert.Equal((true, false), State(connection));
                    Assert.False(player.WalletClosed);
                }
            }

            Assert.Same(session, clients.GetClientByUserId(UserId));
            Assert.Equal(8, connection.QuerySingle<int>("SELECT roomvisits FROM user_statistics WHERE id=7"));
            Assert.Equal(42, connection.QuerySingle<int>("SELECT home_room FROM users_settings WHERE user_id=7"));
            Assert.Equal(23, UserCurrencyStore.Get(connection, UserId, ActivityPointType.Duckets));
            Assert.Equal(17, connection.QuerySingle<int>("SELECT progress FROM user_achievements WHERE userid=7"));
            clock.Advance(TimeSpan.FromMilliseconds(12750));
            player.Save();
            Assert.Equal((false, true), State(connection));
            Assert.Equal(592, connection.QuerySingle<int>("SELECT onlineTime FROM user_statistics WHERE id=7"));
        });
    }

    [RoomComponentDatabaseFact]
    public void RegularSavesAndLogoutCannotOverwriteAReplacement()
    {
        InSchema((connection, database) =>
        {
            var clients = new SharedTestClients();
            var clock = new FakeTimeProvider();
            var (old, _) = Session(clients);
            using var process = StartSaving(old, clock, clients, database);
            Session(clients);
            connection.Execute("UPDATE users SET credits=900 WHERE id=7");
            old.Credits = 1;
            ThreeMinutes(clock);
            old.Save();
            Assert.Equal(900, connection.QuerySingle<int>("SELECT credits FROM users WHERE id=7"));
            Assert.Equal((true, false), State(connection));
        });
    }

    [RoomComponentDatabaseFact]
    public void RegularSavesIgnoreUncertainAndClosedWallets()
    {
        InSchema((connection, database) =>
        {
            var clients = new SharedTestClients();
            var clock = new FakeTimeProvider();
            var (player, _) = Session(clients);
            using var process = StartSaving(player, clock, clients, database);
            player.Credits = 100;
            ThreeMinutes(clock);
            Assert.Equal(100, connection.QuerySingle<int>("SELECT credits FROM users WHERE id=7"));

            player.CurrencyPersistenceUncertain = true;
            player.Credits = 200;
            ThreeMinutes(clock);
            Assert.Equal(100, connection.QuerySingle<int>("SELECT credits FROM users WHERE id=7"));
            player.Save();
            player.CurrencyPersistenceUncertain = false;
            ThreeMinutes(clock);
            Assert.Equal(100, connection.QuerySingle<int>("SELECT credits FROM users WHERE id=7"));
            Assert.False(State(connection).Online);
        });
    }

    [RoomComponentDatabaseFact]
    public void RegularSavesStillWorkAfterTheHomeRoomIsDeleted()
    {
        InSchema((connection, database) =>
        {
            connection.Execute("CREATE TABLE rooms (id INT PRIMARY KEY); INSERT INTO rooms VALUES (42)");
            var clients = new SharedTestClients();
            var clock = new FakeTimeProvider();
            var (player, _) = Session(clients);
            player.HomeRoom = 42;
            using var process = StartSaving(player, clock, clients, database);
            ThreeMinutes(clock);
            connection.Execute("UPDATE users_settings SET home_room=0; DELETE FROM rooms WHERE id=42");
            player.Credits = 123;
            ThreeMinutes(clock);
            Assert.Equal(123, connection.ExecuteScalar<int>("SELECT credits FROM users WHERE id=7"));
            Assert.Equal(0, connection.ExecuteScalar<int>("SELECT home_room FROM users_settings WHERE user_id=7"));
        });
    }

    [RoomComponentDatabaseFact]
    public void FailedRegularSaveRetriesWithCurrentBalancesAndThenResumesItsNormalInterval()
    {
        InSchema((connection, database) =>
        {
            var clients = new SharedTestClients();
            var clock = new FakeTimeProvider();
            var (player, _) = Session(clients);
            using var process = StartSaving(player, clock, clients, database);
            player.Credits = 37;
            clock.Advance(TimeSpan.FromMinutes(1));
            database.BeforeConnection = () => throw new IOException("Save unavailable");
            clock.Advance(TimeSpan.FromMinutes(1));
            database.BeforeConnection = null;
            player.Credits = 41;
            clock.Advance(TimeSpan.FromMinutes(1));

            int Credits() => connection.QuerySingle<int>("SELECT credits FROM users WHERE id=7");

            Assert.Equal(41, Credits());
            player.Credits = 49;
            clock.Advance(TimeSpan.FromMinutes(1));
            clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(41, Credits());
            clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(49, Credits());
        });
    }

    [RoomComponentDatabaseFact]
    public void CurrencyBatchesKeepInputOrderAndValidateEveryTypeBeforeWriting()
    {
        InSchema((connection, _) =>
        {
            var amounts = Enumerable.Range(0, 130).Select(type => KeyValuePair.Create(type, type + 2)).ToArray();
            Assert.Throws<ArgumentOutOfRangeException>(() => UserCurrencyStore.SetMany(connection, UserId, amounts.Append(new(-1, 5))));
            Assert.Empty(UserCurrencyStore.Load(connection, UserId));

            long Inserts() => connection.QuerySingle<long>(
                "SELECT VARIABLE_VALUE FROM information_schema.SESSION_STATUS WHERE VARIABLE_NAME='COM_INSERT'");

            var before = Inserts();
            UserCurrencyStore.SetMany(connection, UserId, amounts.Append(new(1, -3)).Append(new(1, 200)));
            Assert.Equal(3, Inserts() - before);
            amounts[1] = new(1, 200);
            Assert.Equal(amounts, UserCurrencyStore.Load(connection, UserId));
        });
    }

    [RoomComponentDatabaseFact]
    public void FailedProgressSaveRollsBackEveryBalanceAndKeepsProgressForRetry()
    {
        InSchema((connection, database) =>
        {
            using var settings = database.Connection();
            var probe = new ModernWiredDatabaseProbe.ProbeDatabase(settings.ConnectionString);
            var clients = new SharedTestClients();
            var (player, _) = Session(clients);
            var store = new UserPersistenceService(probe, TimeProvider.System, clients);
            player.Credits = 91;
            connection.Execute("UPDATE users SET credits=12 WHERE id=7; " +
                "INSERT INTO user_achievements (userid, `group`, level, progress) VALUES (7,'group_1',3,90)");

            for (var i = 0; i < 130; i++) {
                player.Currencies[i] = i + 1;
                player.Achievements[$"group_{i}"] = new($"group_{i}", 1, i + 2) { ProgressUnsaved = true };
            }

            probe.FailSqlPrefix = "INSERT INTO user_achievements";
            Assert.Throws<ModernWiredDatabaseProbe.InjectedCommandFailure>(() => store.SaveOnline(player));
            Assert.Equal(12, connection.QuerySingle<int>("SELECT credits FROM users WHERE id=7"));
            Assert.Empty(UserCurrencyStore.Load(connection, UserId));
            Assert.All(player.Achievements.Values, a => Assert.True(a.ProgressUnsaved));

            probe.FailSqlPrefix = null;
            probe.Commands = 0;
            store.SaveOnline(player);
            Assert.Equal(7, probe.Commands);
            Assert.Equal(91, connection.QuerySingle<int>("SELECT credits FROM users WHERE id=7"));
            Assert.Equal(player.Currencies.Snapshot(), UserCurrencyStore.Load(connection, UserId));
            Assert.All(player.Achievements.Values, a => Assert.False(a.ProgressUnsaved));
            var saved = connection.Query<(string Name, int Level, int Progress)>(
                "SELECT `group`, level, progress FROM user_achievements WHERE userid=7").ToDictionary(row => row.Name);
            Assert.Equal(130, saved.Count);

            for (var i = 0; i < 130; i++) {
                var row = saved[$"group_{i}"];
                Assert.Equal(i == 1 ? (3, 90) : (1, i + 2), (row.Level, row.Progress));
            }
        });
    }

    private static void ThreeMinutes(FakeTimeProvider clock)
    {
        for (var i = 0; i < 3; i++) {
            clock.Advance(TimeSpan.FromMinutes(1));
        }
    }

    private static ProcessComponent StartSaving(Habbo player, FakeTimeProvider clock, SharedTestClients clients, HabbiconDatabaseTests.TestDatabase database)
    {
        player.Access = UserAccess.Empty;
        player.SessionStartedAt = clock.GetUtcNow();
        player.Persistence = new UserPersistenceService(database, clock, clients);
        player.Persistence.MarkOnline(player.Client!, player.Id);
        var process = new ProcessComponent(TestLogging.For<ProcessComponent>(), clock, new UserProcessStore(database),
            CatalogSnapshotTestSupport.Proxy<IAchievementManager>((_, _) => false),
            CatalogSnapshotTestSupport.Proxy<ISettingsManager>((_, _) => "0"));
        Assert.True(process.Init(player));

        return process;
    }

    private static Authenticator Login(IGameClientManager clients, IUserPersistenceService persistence, Action<Habbo> loaded)
    {
        var tickets = CatalogSnapshotTestSupport.Proxy<ISsoTicketStore>((name, _) => name == nameof(ISsoTicketStore.Consume)
            ? Task.FromResult<int?>(UserId)
            : throw new NotSupportedException(name));
        var users = CatalogSnapshotTestSupport.Proxy<IUserDataFactory>((name, _) =>
        {
            if (name != nameof(IUserDataFactory.Create)) {
                throw new NotSupportedException(name);
            }

            var habbo = new Habbo { Id = UserId, Username = "seven", Access = UserAccess.Empty };
            loaded(habbo);

            return Task.FromResult<Habbo?>(habbo);
        });

        return new Authenticator([], clients, users, tickets, new AccountSessionGate(), persistence, TestLoginThrottle.Off);
    }

    private static (Habbo Habbo, GameClient Session) Session(SharedTestClients clients)
    {
        var habbo = new Habbo
        {
            Id = UserId,
            SessionStartedAt = DateTimeOffset.UtcNow,
            HabboStats = new(0, 0, 0, 0, 0, 0, 0, 0, 0, "")
        };
        var (session, _) = HabbiconTestSupport.Client(habbo);
        habbo.Client = session;
        clients.Online[UserId] = session;

        return (habbo, session);
    }

    private static (bool Online, bool LastOnlineStamped) State(MySqlConnection connection) =>
        connection.QuerySingle<(bool, bool)>("SELECT online, last_online IS NOT NULL FROM users WHERE id = @UserId", new { UserId });

    private static void InSchema(Action<MySqlConnection, HabbiconDatabaseTests.TestDatabase> run) =>
        InSchemaAsync((connection, database) =>
        {
            run(connection, database);

            return Task.CompletedTask;
        }).GetAwaiter().GetResult();

    private static async Task InSchemaAsync(Func<MySqlConnection, HabbiconDatabaseTests.TestDatabase, Task> run)
    {
        var options = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ROOM_COMPONENT_DATABASE")!)
        {
            AllowUserVariables = true,
            AllowZeroDateTime = true,
            ConvertZeroDateTime = true
        };
        using var admin = new MySqlConnection(options.ConnectionString);
        admin.Open();
        var schema = "task_user_online_" + Guid.NewGuid().ToString("N");
        admin.Execute($"CREATE DATABASE `{schema}`");

        try {
            options.Database = schema;
            using var connection = new MySqlConnection(options.ConnectionString);
            connection.Open();
            var install = File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql"));

            // Only these tables are copied, so their keys to rooms and groups have nothing to check against.
            connection.Execute("SET FOREIGN_KEY_CHECKS = 0");

            foreach (var table in new[] { "users", "users_settings", "user_statistics", "user_currencies", "user_achievements" }) {
                connection.Execute(Regex.Match(install, $@"CREATE TABLE `{table}` \([\s\S]*?\) ENGINE=[^;]+;").Value);
            }

            connection.Execute("INSERT INTO users (id, username, online) VALUES (@UserId, 'seven', false); " +
                "INSERT INTO users_settings (user_id) VALUES (@UserId); INSERT INTO user_statistics (id) VALUES (@UserId)", new { UserId });
            await run(connection, new HabbiconDatabaseTests.TestDatabase(options.ConnectionString));
        }
        finally {
            admin.Execute($"DROP DATABASE `{schema}`");
        }
    }
}
