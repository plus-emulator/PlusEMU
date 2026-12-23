using Dapper;
using MySqlConnector;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.Catalog.TargetedOffers;
using Xunit;

namespace Plus.Tests;

public sealed class TargetedOfferDatabaseFactAttribute : FactAttribute
{
    public TargetedOfferDatabaseFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PLUS_TARGETED_OFFER_TEST_CONNECTION_STRING"))) {
            Skip = "Set PLUS_TARGETED_OFFER_TEST_CONNECTION_STRING to a server that can create and drop disposable task_targeted_offer_tests_ schemas.";
        }
    }
}

/// <summary>Migration 211 and the targeted offer store on a real MariaDB schema built from the fresh install.</summary>
public sealed class TargetedOfferDatabaseTests
{
    private const string Migration = "Database/Migrations/211_TargetedOffers.sql";
    private static readonly DateTimeOffset Now = new(2040, 2, 3, 4, 5, 6, TimeSpan.Zero);

    [TargetedOfferDatabaseFact]
    public void MigrationCreatesTheFreshInstallTablesAndARerunChangesNothing()
    {
        WithSchema((connection, _) =>
        {
            var fresh = Shapes(connection);
            connection.Execute("DROP TABLE user_targeted_offers; DROP TABLE targeted_offers");

            connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo(Migration)));
            connection.Execute("INSERT INTO targeted_offers (id, catalog_offer_id, description) VALUES (1, 30, 'kept')");
            connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo(Migration)));

            connection.Execute("DELETE FROM targeted_offers");
            connection.Execute("ALTER TABLE targeted_offers AUTO_INCREMENT = 1");
            Assert.Equal(fresh, Shapes(connection));
        });
    }

    [TargetedOfferDatabaseFact]
    public void AvailableListsEnabledUnexpiredOffersTheUserHasNotBoughtUpLowestIdFirst()
    {
        WithSchema((connection, store) =>
        {
            Insert(connection, 5, purchaseLimit: 3, expiresAt: Now.AddMinutes(10));
            Insert(connection, 1);
            Insert(connection, 2, enabled: false);
            Insert(connection, 3, expiresAt: Now);
            Insert(connection, 4, purchaseLimit: 2);
            Insert(connection, 6);
            connection.Execute("INSERT INTO user_targeted_offers (user_id, offer_id, tracking_state, purchased) VALUES (1, 4, 1, 2), (1, 5, 4, 1), (2, 6, 1, 1)");

            var offers = store.Available(1, Now);

            Assert.Equal([1, 5, 6], offers.Select(offer => offer.Id));
            Assert.Equal(new TargetedOffer(5, "offer5", 30, "Title 5", "Text 5", "image5.png", "icon5.png", new(25, 10, 5), 3, Now.AddMinutes(10), 4, 1),
                offers[1]);
            Assert.Equal((0, 0, (DateTimeOffset?)null), (offers[2].TrackingState, offers[2].Purchased, offers[2].ExpiresAt));
            Assert.Equal([1, 4, 5], store.Available(2, Now).Select(offer => offer.Id));
        });
    }

    [TargetedOfferDatabaseFact]
    public void SaveStateUpsertsTheStateOfAnExistingOfferOnly()
    {
        WithSchema((connection, store) =>
        {
            Insert(connection, 1);
            connection.Execute("INSERT INTO user_targeted_offers (user_id, offer_id, purchased) VALUES (2, 1, 1)");

            Assert.True(store.SaveState(1, 1, 1));
            Assert.True(store.SaveState(1, 1, 4));
            Assert.True(store.SaveState(1, 1, 4));
            Assert.True(store.SaveState(2, 1, 6));
            Assert.False(store.SaveState(1, 99, 1));

            Assert.Equal([(1, 1, 4, 0), (2, 1, 6, 1)], Rows(connection));
        });
    }

    [TargetedOfferDatabaseFact]
    public void ClaimRaisesWhatTheUserBoughtUpToTheLimit()
    {
        WithSchema((connection, store) =>
        {
            Insert(connection, 1, purchaseLimit: 3);
            connection.Execute("INSERT INTO user_targeted_offers (user_id, offer_id, tracking_state) VALUES (1, 1, 4)");

            Assert.True(Claim(connection, store, 1, 1, 2));
            Assert.False(Claim(connection, store, 1, 1, 2));
            Assert.True(Claim(connection, store, 1, 1, 1));
            Assert.False(Claim(connection, store, 1, 1, 1));
            Assert.True(Claim(connection, store, 2, 1, 3));

            Assert.Equal([(1, 1, 4, 3), (2, 1, 0, 3)], Rows(connection));
        });
    }

    [TargetedOfferDatabaseFact]
    public void ClaimRefusesAnOfferThatIsNoLongerAvailable()
    {
        WithSchema((connection, store) =>
        {
            Insert(connection, 1, enabled: false);
            Insert(connection, 2, expiresAt: Now);
            Insert(connection, 3, expiresAt: Now.AddSeconds(1));

            Assert.False(Claim(connection, store, 1, 1, 1));
            Assert.False(Claim(connection, store, 1, 2, 1));
            Assert.False(Claim(connection, store, 1, 99, 1));
            Assert.True(Claim(connection, store, 1, 3, 1));

            Assert.Equal([(1, 3, 0, 1)], Rows(connection).Where(row => row.Purchased > 0));
        });
    }

    [TargetedOfferDatabaseFact]
    public void ARolledBackClaimStoresNothing()
    {
        WithSchema((connection, store) =>
        {
            Insert(connection, 1, purchaseLimit: 3);

            using (var transaction = connection.BeginTransaction()) {
                Assert.True(store.Claim(connection, transaction, 1, 1, 2, Now));
                transaction.Rollback();
            }

            Assert.Empty(Rows(connection));
            Assert.True(Claim(connection, store, 1, 1, 3));
        });
    }

    private static bool Claim(MySqlConnection connection, TargetedOfferStore store, int userId, int offerId, int amount)
    {
        using var transaction = connection.BeginTransaction();
        var claimed = store.Claim(connection, transaction, userId, offerId, amount, Now);
        transaction.Commit();

        return claimed;
    }

    private static void Insert(MySqlConnection connection, int id, int purchaseLimit = 1, DateTimeOffset? expiresAt = null, bool enabled = true) =>
        connection.Execute("""
            INSERT INTO targeted_offers (id, identifier, catalog_offer_id, title, description, image_url, icon_url, price_credits, price_points, points_type,
                purchase_limit, expires_at, enabled)
            VALUES (@id, CONCAT('offer', @id), 30, CONCAT('Title ', @id), CONCAT('Text ', @id), CONCAT('image', @id, '.png'), CONCAT('icon', @id, '.png'),
                25, 10, 5, @purchaseLimit, @expiresAt, @enabled)
            """, new { id, purchaseLimit, expiresAt = expiresAt?.UtcDateTime, enabled });

    private static (int UserId, int OfferId, int TrackingState, int Purchased)[] Rows(MySqlConnection connection) =>
        connection.Query<(int, int, int, int)>("SELECT user_id, offer_id, tracking_state, purchased FROM user_targeted_offers ORDER BY user_id, offer_id")
            .ToArray();

    private static string[] Shapes(MySqlConnection connection) =>
        new[] { "targeted_offers", "user_targeted_offers" }.Select(table => connection.QuerySingle<(string, string)>($"SHOW CREATE TABLE `{table}`").Item2).ToArray();

    // Users 1 and 2, and catalog offer 30.
    private static void WithSchema(Action<MySqlConnection, TargetedOfferStore> body)
    {
        var server = Environment.GetEnvironmentVariable("PLUS_TARGETED_OFFER_TEST_CONNECTION_STRING")!;
        var schema = "task_targeted_offer_tests_" + Guid.NewGuid().ToString("N")[..12];
        var options = new MySqlConnectionStringBuilder(server) { Database = schema, AllowZeroDateTime = true, ConvertZeroDateTime = true };

        using (var admin = new MySqlConnection(server)) {
            admin.Open();
            admin.Execute($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");
        }

        try {
            using var connection = new MySqlConnection(options.ConnectionString);
            connection.Open();
            var fresh = File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql"));

            connection.Execute("SET FOREIGN_KEY_CHECKS = 0");

            foreach (var table in new[] { "users", "catalog_offers", "targeted_offers", "user_targeted_offers" }) {
                connection.Execute(ExtractTable(fresh, table));
            }

            connection.Execute("SET FOREIGN_KEY_CHECKS = 1");

            connection.Execute("INSERT INTO users (id, username, auth_ticket) VALUES (1, 'one', ''), (2, 'two', '')");
            connection.Execute("INSERT INTO catalog_offers (id, localization_key) VALUES (30, 'chair_offer')");
            body(connection, new TargetedOfferStore(new HabbiconDatabaseTests.TestDatabase(options.ConnectionString)));
        }
        finally {
            using var admin = new MySqlConnection(server);
            admin.Open();
            admin.Execute($"DROP DATABASE IF EXISTS `{schema}`");
        }
    }

    private static string ExtractTable(string dump, string table)
    {
        var start = dump.IndexOf($"CREATE TABLE `{table}` (", StringComparison.Ordinal);

        if (start < 0) {
            throw new InvalidOperationException($"The fresh install has no table {table}.");
        }

        var end = dump.IndexOf(';', dump.IndexOf("ENGINE=", start, StringComparison.Ordinal));

        return dump[start..(end + 1)];
    }
}
