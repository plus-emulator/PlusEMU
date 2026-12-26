using Dapper;
using MySqlConnector;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Games.SnowStorm;
using Plus.HabboHotel.Users;
using Xunit;
using static Plus.Tests.SnowStorm.SnowStormTestSupport;

namespace Plus.Tests.SnowStorm;

public class SnowStormStoreDatabaseTests
{
    private const string Variable = "PLUS_SNOWWAR_TEST_CONNECTION_STRING";
    private static readonly DateTimeOffset Now = new(2026, 10, 7, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = DateOnly.FromDateTime(Now.UtcDateTime);

    [SnowStormDatabaseFact]
    public void InterruptedSnowStormStartKeepsThePlayersGames()
    {
        WithSchema(connectionString =>
        {
            var database = new HabbiconDatabaseTests.TestDatabase(connectionString);
            var store = new SnowStormStore(database);
            using var connection = new MySqlConnection(connectionString);
            connection.Execute("INSERT INTO snowwar_game_tokens (user_id,games) VALUES (1,1)");
            var bought = new SnowStormEntry(1);
            Assert.True(store.TryReserveGame(bought, Today, 0));
            Assert.True(store.TryReserveGame(new(2), Today, 1));
            Assert.Equal(0, store.GetAccount(1, Today).Tokens);
            Assert.Equal(1, store.GetAccount(2, Today).FreeGamesUsedToday);

            var restarted = new SnowStormStore(database);
            Assert.Equal(1, restarted.GetAccount(1, Today).Tokens);
            Assert.Equal(0, restarted.GetAccount(2, Today).FreeGamesUsedToday);
            store.RefundGame(bought);
            Assert.Equal(1, restarted.GetAccount(1, Today).Tokens);
        });
    }

    [SnowStormDatabaseFact]
    public void CancellingAFreeGameRestoresOnlyTodaysAllowance()
    {
        WithSchema(connectionString =>
        {
            var store = new SnowStormStore(new HabbiconDatabaseTests.TestDatabase(connectionString));
            var entry = new SnowStormEntry(1);
            Assert.True(store.TryReserveGame(entry, Today, 1));
            store.RefundGame(entry);
            store.RefundGame(entry);
            Assert.Equal(new SnowStormAccount(0, 0, 0), store.GetAccount(1, Today));
            Assert.Equal(1, store.GetAccount(1, Today.AddDays(1)).GamesLeft(1));
        });
    }

    [SnowStormDatabaseFact]
    public void SnowStormCommitsEntriesWithTheWholeResult()
    {
        WithSchema(connectionString =>
        {
            var database = new HabbiconDatabaseTests.TestDatabase(connectionString);
            var store = new SnowStormStore(database);
            using var connection = new MySqlConnection(connectionString);
            connection.Execute("""
                INSERT INTO snowwar_game_tokens (user_id,games) VALUES (1,1),(2,1);
                CREATE TRIGGER reject_score BEFORE INSERT ON snowwar_scores FOR EACH ROW
                BEGIN
                    IF NEW.user_id = 2 THEN SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='reject second score'; END IF;
                END;
                """);

            Play(store);
            Assert.Equal(2, connection.ExecuteScalar<int>("SELECT SUM(games) FROM snowwar_game_tokens"));
            Assert.Equal(0, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM snowwar_scores"));
            connection.Execute("DROP TRIGGER reject_score");
            Play(store);
            Assert.Equal(0, connection.ExecuteScalar<int>("SELECT SUM(games) FROM snowwar_game_tokens"));
            Assert.Equal(2, connection.ExecuteScalar<int>("SELECT SUM(matches) FROM snowwar_scores"));
        });
    }

    [SnowStormDatabaseFact]
    public void LeavingARunningSnowStormGameCostsOneGameAndStoresNoScoreForTheLeaver()
    {
        WithSchema(connectionString =>
        {
            using var connection = new MySqlConnection(connectionString);
            connection.Execute("INSERT INTO snowwar_game_tokens (user_id,games) VALUES (1,2),(2,1)");
            Play(new SnowStormStore(new HabbiconDatabaseTests.TestDatabase(connectionString)), leave: true);
            Assert.Equal(1, connection.QuerySingle<int>("SELECT games FROM snowwar_game_tokens WHERE user_id=1"));
            Assert.Equal(2, connection.QuerySingle<int>("SELECT user_id FROM snowwar_scores"));
        });
    }

    private static void Play(SnowStormStore store, bool leave = false)
    {
        var clock = new TestClock();
        using var manager = Manager(store, clock, null, ("gamecenter.games.free.daily", "0"), ("gamecenter.snowwar.game.length.seconds", "10"));
        var ann = Player(1, "Ann");
        var bo = Player(2, "Bo");
        manager.QuickJoin(ann.Client);
        manager.QuickJoin(bo.Client);
        manager.Tick();
        clock.Advance(TimeSpan.FromSeconds(15));
        manager.Tick();
        Assert.Equal(ServerPacketHeader.Game2StageLoadComposer, ann.Sent[^1].Header);
        manager.LoadStageReady(ann.Client);
        manager.LoadStageReady(bo.Client);
        manager.Tick();
        clock.Advance(TimeSpan.FromSeconds(5));
        manager.Tick();

        if (leave) {
            manager.ExitGame(ann.Client);
            manager.Tick();
            manager.ExitGame(ann.Client);
            manager.Tick();
            Assert.Contains(ann.Sent, packet => packet.Header == ServerPacketHeader.Game2UserBlockedComposer);

            return;
        }

        clock.Advance(TimeSpan.FromSeconds(11));

        for (var tick = 0; tick < 7; tick++) {
            manager.Tick();
        }

        Assert.Equal(ServerPacketHeader.Game2GameEndingComposer, ann.Sent[^1].Header);
    }

    [SnowStormDatabaseFact]
    public void GamesTokensScoresAndLeaderboardsRoundTrip()
    {
        WithSchema(connectionString =>
        {
            var store = new SnowStormStore(new HabbiconDatabaseTests.TestDatabase(connectionString));

            // Two free games a day, then bought games; the purchase debits before it credits, in one transaction.
            Assert.Equal(new SnowStormAccount(0, 0, 0), store.GetAccount(1, Today));
            var first = new SnowStormEntry(1);
            var second = new SnowStormEntry(1);
            Assert.True(store.TryReserveGame(first, Today, 2));
            Assert.True(store.TryReserveGame(second, Today, 2));
            Assert.False(store.TryReserveGame(new(1), Today, 2));
            var poor = new Habbo { Id = 2, Credits = 5 };
            Assert.Null(store.Purchase(poor, 1));
            Assert.Equal(5, poor.Credits);
            var habbo = new Habbo { Id = 1, Credits = 50, Duckets = 7 };
            Assert.Equal(10, store.Purchase(habbo, 1)!.Games);
            Assert.Equal(40, habbo.Credits);
            var bought = new SnowStormEntry(1);
            var free = new SnowStormEntry(3);
            Assert.True(store.TryReserveGame(bought, Today, 2));
            Assert.True(store.TryReserveGame(free, Today, 1));
            Assert.Equal(new SnowStormAccount(0, 2, 9), store.GetAccount(1, Today));
            store.RefundGame(bought);
            store.RefundGame(free);
            Assert.Equal(new SnowStormAccount(0, 2, 10), store.GetAccount(1, Today));
            Assert.Equal(new SnowStormAccount(0, 0, 0), store.GetAccount(3, Today));
            Assert.Equal(0, store.GetAccount(1, Today.AddDays(1)).FreeGamesUsedToday);
            Assert.Null(store.Purchase(habbo, 99));
            Assert.Equal(["GET_SNOWWAR_TOKENS", "GET_SNOWWAR_TOKENS2", "GET_SNOWWAR_TOKENS3"], store.GetOffers().Select(offer => offer.LocalizationId));

            using (var connection = new MySqlConnection(connectionString)) {
                Assert.Equal(40, connection.QuerySingle<int>("SELECT credits FROM users WHERE id = 1"));
                Assert.Equal(7, connection.QuerySingle<int>("SELECT amount FROM user_currencies WHERE user_id = 1 AND type = 0"));
            }

            var week = SnowStormStore.WeekStart(Now);
            store.RecordScores(week, [(first, 30), (new(2), 50), (new(3), 10)]);
            store.RecordScores(week, [(second, 5)]);
            store.RecordScores(week.AddDays(-7), [(new(4), 100)]);
            Assert.Equal(2, store.GetAccount(1, Today).GamesPlayed);
            Assert.Equal(new Dictionary<int, int> { [1] = 35, [4] = 100 }, store.GetTotalScores([1, 4]));

            var total = store.LoadLeaderboard(new(SnowStormLeaderboardKind.Total, 1, 0, 1, 8, 50), Now);
            Assert.Equal([(4, 100, 1), (2, 50, 2), (1, 35, 3), (3, 10, 4)], total.Entries.Select(entry => (entry.UserId, entry.Score, entry.Rank)));
            Assert.Equal(("Dee", "look4", "f"), (total.Entries[0].Name, total.Entries[0].Figure, total.Entries[0].Gender));
            Assert.Equal(4, total.TotalListSize);
            Assert.Null(total.Week);

            var around = store.LoadLeaderboard(new(SnowStormLeaderboardKind.Total, 3, 0, -1, 2, 2), Now);
            Assert.Equal([3, 4], around.Entries.Select(entry => entry.Rank));

            var weekly = store.LoadLeaderboard(new(SnowStormLeaderboardKind.Weekly, 1, 0, 1, 8, 50), Now);
            Assert.Equal([2, 1, 3], weekly.Entries.Select(entry => entry.UserId));
            Assert.Equal(new SnowStormLeaderboardWeek(2026, 41, 1, 0, SnowStormStore.MinutesUntilReset(Now)), weekly.Week);
            var lastWeek = store.LoadLeaderboard(new(SnowStormLeaderboardKind.Weekly, 1, 5, 1, 8, 50), Now);
            Assert.Equal((1, 40, 4), (lastWeek.Week!.CurrentOffset, lastWeek.Week.Week, Assert.Single(lastWeek.Entries).UserId));

            var friends = store.LoadLeaderboard(new(SnowStormLeaderboardKind.Friends, 1, 0, 1, 8, 50), Now);
            Assert.Equal([(2, 1), (1, 2)], friends.Entries.Select(entry => (entry.UserId, entry.Rank)));

            var groups = store.LoadLeaderboard(new(SnowStormLeaderboardKind.TotalGroup, 1, 0, -1, 8, 50), Now);
            Assert.Equal(new SnowStormLeaderboardEntry(7, 45, 1, "Snow", "b1", "g"), Assert.Single(groups.Entries));
            Assert.Equal(7, groups.FavouriteGroupId);
        });
    }

    [SnowStormDatabaseFact]
    public void ALostSnowStormPurchaseReplyCannotReopenTheOldWallet()
    {
        WithSchema(connectionString =>
        {
            var database = new HabbiconDatabaseTests.TestDatabase(connectionString);
            var store = new SnowStormStore(new MarketplaceCommitFaultDatabase(database, commit: true, skip: 1));
            var habbo = new Habbo { Id = 1, Credits = 50 };
            using var connection = new MySqlConnection(connectionString);
            connection.Execute("CREATE TRIGGER reject_tokens BEFORE INSERT ON snowwar_game_tokens FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='tokens failed'");
            Assert.Throws<MySqlException>(() => new SnowStormStore(database).Purchase(habbo, 1));
            Assert.Equal(50, habbo.Credits);
            Assert.Equal(50, connection.QuerySingle<int>("SELECT credits FROM users WHERE id=1"));
            Assert.Equal(0, connection.QuerySingle<int>("SELECT COUNT(*) FROM snowwar_game_tokens WHERE user_id=1"));
            connection.Execute("DROP TRIGGER reject_tokens");

            Assert.Throws<MarketplaceCommitFaultDatabase.CommitFailure>(() => store.Purchase(habbo, 1));
            Assert.True(habbo.CurrencyPersistenceUncertain);
            Assert.Null(store.Purchase(habbo, 1));
            Assert.Equal(40, connection.QuerySingle<int>("SELECT credits FROM users WHERE id=1"));
            Assert.Equal(10, connection.QuerySingle<int>("SELECT games FROM snowwar_game_tokens WHERE user_id=1"));
        });
    }

    [SnowStormDatabaseFact]
    public void PurchasesDebitTheOfferPointsTypeFromUserCurrencies()
    {
        WithSchema(connectionString =>
        {
            var store = new SnowStormStore(new HabbiconDatabaseTests.TestDatabase(connectionString));
            using var connection = new MySqlConnection(connectionString);
            connection.Execute("INSERT INTO snowwar_token_offers (localization_id, price_credits, price_points, points_type, games, order_num) VALUES " +
                "('DIAMOND_TOKENS', 0, 3, 5, 5, 4), ('SEASONAL_TOKENS', 1, 4, 101, 7, 5), ('DUCKET_TOKENS', 0, 6, 0, 2, 6)");
            var offers = connection.Query<(string, int)>("SELECT localization_id, id FROM snowwar_token_offers").ToDictionary(row => row.Item1, row => row.Item2);
            var habbo = new Habbo { Id = 1, Credits = 50, Duckets = 7, Diamonds = 4 };
            habbo.Currencies[101] = 3;

            // Diamonds and duckets come from their own rows; the other balances stay as they are.
            Assert.Equal(5, store.Purchase(habbo, offers["DIAMOND_TOKENS"])!.Games);
            Assert.Equal(2, store.Purchase(habbo, offers["DUCKET_TOKENS"])!.Games);
            Assert.Equal((50, 1, 1, 3), (habbo.Credits, habbo.Duckets, habbo.Diamonds, habbo.Currencies[101]));
            Assert.Equal([(0, 1), (5, 1)], connection.Query<(int, int)>("SELECT type, amount FROM user_currencies WHERE user_id = 1 ORDER BY type"));

            // A seasonal currency the user cannot cover charges nothing; once covered it is debited and its row created.
            Assert.Null(store.Purchase(habbo, offers["SEASONAL_TOKENS"]));
            Assert.Equal((50, 3), (habbo.Credits, habbo.Currencies[101]));
            Assert.Equal(7, store.GetAccount(1, Today).Tokens);
            habbo.Currencies[101] = 10;
            Assert.Equal(7, store.Purchase(habbo, offers["SEASONAL_TOKENS"])!.Games);
            Assert.Equal((49, 6), (habbo.Credits, habbo.Currencies[101]));
            Assert.Equal(6, connection.QuerySingle<int>("SELECT amount FROM user_currencies WHERE user_id = 1 AND type = 101"));
            Assert.Equal(49, connection.QuerySingle<int>("SELECT credits FROM users WHERE id = 1"));
            Assert.Equal(14, store.GetAccount(1, Today).Tokens);
        });
    }

    [SnowStormDatabaseFact]
    public void PurchaseKeepsAForfeitWhileItWaitsForTheWallet()
    {
        WithSchema(connectionString =>
        {
            var store = new SnowStormStore(new HabbiconDatabaseTests.TestDatabase(connectionString));
            var habbo = new Habbo { Id = 1, Credits = 50 };
            var first = new SnowStormEntry(1);
            var second = new SnowStormEntry(1);
            using var gate = new MySqlConnection(connectionString);
            gate.Open();
            gate.Execute("INSERT INTO snowwar_game_tokens (user_id,games) VALUES (1,2)");
            Assert.True(store.TryReserveGame(first, Today, 0));
            Assert.True(store.TryReserveGame(second, Today, 0));
            store.RefundGame(first);

            // The purchase reads its offer before the other game ends.
            using var hold = gate.BeginTransaction();
            gate.Execute("SELECT id FROM users WHERE id = 1 FOR UPDATE", transaction: hold);
            var purchase = Task.Run(() => store.Purchase(habbo, 1));
            using var observer = new MySqlConnection(connectionString);
            var waiting = 0L;

            for (var elapsed = System.Diagnostics.Stopwatch.StartNew(); waiting == 0 && elapsed.Elapsed < TimeSpan.FromSeconds(10); Thread.Sleep(200)) {
                waiting = observer.ExecuteScalar<long>("""
                    SELECT COUNT(*) FROM information_schema.INNODB_LOCK_WAITS w
                    JOIN information_schema.INNODB_TRX blocking ON blocking.trx_id = w.blocking_trx_id
                    WHERE blocking.trx_mysql_thread_id = @blocker
                    """, new { blocker = gate.ServerThread });
            }

            store.ForfeitGame(second);
            hold.Rollback();
            Assert.Equal(10, purchase.GetAwaiter().GetResult()!.Games);
            Assert.Equal(1, waiting);
            Assert.Equal(11, store.GetAccount(1, Today).Tokens);
            Assert.Equal(40, habbo.Credits);
            Assert.Equal(40, observer.QuerySingle<int>("SELECT credits FROM users WHERE id = 1"));
        });
    }

    private static void WithSchema(Action<string> body)
    {
        var server = Environment.GetEnvironmentVariable(Variable)!;
        var schema = "snowwar_tests_" + Guid.NewGuid().ToString("N")[..12];
        // Same date options as Plus.Database: DATE columns then read back as MySqlDateTime, not DateTime.
        var options = new MySqlConnectionStringBuilder(server) { Database = schema, AllowZeroDateTime = true, ConvertZeroDateTime = true };

        using (var admin = new MySqlConnection(server)) {
            admin.Execute($"CREATE DATABASE `{schema}`");
        }

        try {
            using (var connection = new MySqlConnection(options.ConnectionString)) {
                connection.Execute("""
                    CREATE TABLE users (id INT PRIMARY KEY, username VARCHAR(125), look CHAR(255), gender ENUM('M','F'), credits INT, activity_points INT, vip_points INT, gotw_points INT) ENGINE=InnoDB;
                    CREATE TABLE messenger_friendships (user_one_id INT UNSIGNED, user_two_id INT UNSIGNED, relationship INT NOT NULL DEFAULT 0, PRIMARY KEY (user_one_id, user_two_id));
                    CREATE TABLE `groups` (id INT UNSIGNED PRIMARY KEY, name VARCHAR(50), badge VARCHAR(50));
                    CREATE TABLE user_statistics (id INT PRIMARY KEY, groupid INT NOT NULL DEFAULT 0);
                    CREATE TABLE server_settings (`key` VARCHAR(255) PRIMARY KEY, `value` TEXT NOT NULL, description TEXT NOT NULL);
                    INSERT INTO users VALUES (1, 'Ann', 'look1', 'F', 50, 7, 0, 0), (2, 'Bo', 'look2', 'M', 5, 0, 0, 0), (3, 'Cy', 'look3', 'M', 0, 0, 0, 0), (4, 'Dee', 'look4', 'F', 0, 0, 0, 0);
                    INSERT INTO messenger_friendships (user_one_id, user_two_id) VALUES (1, 2), (2, 1);
                    INSERT INTO `groups` VALUES (7, 'Snow', 'b1');
                    INSERT INTO user_statistics VALUES (1, 7), (2, 0), (3, 7), (4, 0);
                    """);
                // Balances move to user_currencies as on a live hotel.
                connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/59_UserCurrencies.sql")));
                // The update must be rerunnable.
                var update = File.ReadAllText(HabbiconPacketTests.Repo("Resources/SQLs/Updates/57_SnowStorm.sql"));
                connection.Execute(update);
                connection.Execute(update);
                Assert.Equal("1", connection.ExecuteScalar<string>("SELECT `value` FROM server_settings WHERE `key` = 'gamecenter.snowwar.enabled'"));
                var rayGuns = File.ReadAllText(HabbiconPacketTests.Repo("Resources/SQLs/Updates/58_SnowStormRayGuns.sql"));
                connection.Execute(rayGuns);
                connection.Execute(rayGuns);
                Assert.Equal("1", connection.ExecuteScalar<string>("SELECT `value` FROM server_settings WHERE `key` = 'gamecenter.snowwar.raygun.enabled'"));
            }

            body(options.ConnectionString);
        }
        finally {
            using var admin = new MySqlConnection(server);
            admin.Execute($"DROP DATABASE IF EXISTS `{schema}`");
        }
    }
}

public sealed class SnowStormDatabaseFactAttribute : FactAttribute
{
    public SnowStormDatabaseFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PLUS_SNOWWAR_TEST_CONNECTION_STRING"))) {
            Skip = "Set PLUS_SNOWWAR_TEST_CONNECTION_STRING to a server that can create and drop disposable snowwar_tests_ schemas.";
        }
    }
}
