using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;
using Plus.Database;
using Plus.Database.Migrator;
using Xunit;

namespace Plus.Tests;

/// <summary>
/// A new hotel gets the same catalogue as an upgraded one. Migration 206 repairs the New Additions page of hotels whose first start
/// ran the older catalogue migrations over an already finished FreshInstall.sql.
/// </summary>
public sealed class FreshInstallCatalogTests
{
    private const string OrderMigration = "206_WiredNewAdditionsOrder.sql";

    private static readonly int[] TraxPacks = [35633, 35634];
    private static readonly int[] PetOffers = [35651, 35632];
    private static readonly int[] ContextMenuOffers = [35672, 35663];
    private static readonly int[] WiredUiOffers = [35666, 35665, 35659, 35660, 35650, 35645, 35670, 35671, 35667];
    private static readonly int[] CinematicOffers =
        [35638, 35643, 35641, 35640, 35644, 35639, 35635, 35636, 35642, 35637, 35656, 35657, 35662, 35668, 35655];
    private static readonly int[] MessageOffers = [35254, 35256, 35250, 35255, 35249, 35261];

    // Sold in the normal catalogue only: the Web API box and its deal.
    private static readonly int[] WebApiOffers = [1900000350, 35273];

    private static readonly int[] OctoberOffers =
        [35257, 35252, 35251, 35264, 35262, 35259, .. WebApiOffers, 35246, 35263, 35253, 34996, 34999, 35000, 34997, 34998, 34995];

    private static readonly int[] NewAdditions =
        [35652, .. TraxPacks, .. CinematicOffers, 35631, 35669, .. ContextMenuOffers, .. PetOffers, .. WiredUiOffers, .. MessageOffers, .. OctoberOffers];

    private enum FreshRelease
    {
        // v1.10.0 and v1.10.1 have the context menu offers but not the pet offers.
        ContextMenu,
        // v1.11.0 to v1.14.0 have both.
        PetMovement
    }

    [SchemaMigrationDatabaseFact]
    public async Task ANewHotelHasTheCatalogueOfAnUpgradedHotel()
    {
        await WithNewHotel(async hotel =>
        {
            Assert.Empty(hotel.Applied());
            AssertWiredOrder(hotel);
            var fresh = hotel.Places();

            hotel.RemoveOffers([.. ContextMenuOffers, .. PetOffers, .. WiredUiOffers, 35669, .. CinematicOffers, 35652, .. TraxPacks, 35631],
                "wired_ui", "wired_cine");
            hotel.ForgetMigrationsFrom(193);
            Assert.NotEqual(fresh, hotel.Places());
            await hotel.Start();

            Assert.Equal(fresh, hotel.Places());
        });
    }

    [SchemaMigrationDatabaseFact]
    public Task AHotelInstalledFreshWithTheContextMenuOffersGetsTheRightOrder() => AMixedPageGetsTheRightOrder(FreshRelease.ContextMenu);

    [SchemaMigrationDatabaseFact]
    public Task AHotelInstalledFreshWithThePetOffersGetsTheRightOrder() => AMixedPageGetsTheRightOrder(FreshRelease.PetMovement);

    private static async Task AMixedPageGetsTheRightOrder(FreshRelease release)
    {
        await WithNewHotel(async hotel =>
        {
            var fresh = hotel.Places();

            await hotel.InstallFreshLike(release);
            Assert.NotEmpty(hotel.SharedPositions());
            await hotel.Start();

            AssertWiredOrder(hotel);
            // These hotels also sell the Context Menu Item on Wired Add-Ons. It stays there.
            Assert.Equal(fresh, hotel.Places().Where(place => !(place.Contains("|wired_addons|") && place.EndsWith("|35672|wf_xtra_context_menu_item"))));
        });
    }

    [SchemaMigrationDatabaseFact]
    public async Task AHotelsOwnOfferKeepsItsPlaceOnAMixedPage()
    {
        await WithNewHotel(async hotel =>
        {
            await hotel.InstallFreshLike(FreshRelease.PetMovement);
            hotel.Execute("INSERT INTO catalog_offers (id, localization_key, cost_credits) VALUES (2100000077, 'own_first', 1), (2100000078, 'own_last', 1); " +
                          "INSERT INTO catalog_page_offers (page_id, offer_id, position) SELECT id, 2100000077, -1 FROM catalog_pages WHERE link = 'wired_new'; " +
                          "INSERT INTO catalog_page_offers (page_id, offer_id, position) SELECT id, 2100000078, 99 FROM catalog_pages WHERE link = 'wired_new'; " +
                          "DELETE FROM catalog_offers WHERE id = 35253");

            await hotel.Start();

            Assert.Equal([2100000077, .. NewAdditions.Except([35253]), 2100000078], hotel.Page("NORMAL", "wired_new"));
            Assert.Empty(hotel.SharedPositions());
        });
    }

    [SchemaMigrationDatabaseFact]
    public async Task APageTheHotelOrderedItselfStaysTheSame()
    {
        await WithNewHotel(async hotel =>
        {
            await hotel.InstallFreshLike(FreshRelease.PetMovement);
            hotel.Execute("UPDATE catalog_page_offers po JOIN catalog_pages p ON p.id = po.page_id SET po.position = -1 " +
                          "WHERE p.link = 'wired_new' AND p.catalog_mode = 'NORMAL' AND po.offer_id = 35253; " +
                          "UPDATE catalog_page_offers po JOIN catalog_pages p ON p.id = po.page_id SET po.position = po.offer_id " +
                          "WHERE p.link = 'wired_new' AND p.catalog_mode = 'BUILDERS_CLUB'");
            var own = hotel.Places();

            await hotel.Start();

            Assert.Equal(own, hotel.Places());
        });
    }

    private static void AssertWiredOrder(Hotel hotel)
    {
        Assert.Empty(hotel.SharedPositions());
        Assert.Equal(NewAdditions, hotel.Page("NORMAL", "wired_new"));
        Assert.Equal(NewAdditions.Except([.. TraxPacks, .. WebApiOffers]), hotel.Page("BUILDERS_CLUB", "wired_new"));
    }

    private static async Task WithNewHotel(Func<Hotel, Task> body)
    {
        var server = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable(SchemaMigrationDatabaseFactAttribute.Variable)) { AllowUserVariables = true };
        var schema = "fresh_catalog_" + Guid.NewGuid().ToString("N");
        using var root = new MySqlConnection(server.ConnectionString);
        root.Execute($"CREATE DATABASE `{schema}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");

        try {
            server.Database = schema;
            using var connection = new MySqlConnection(server.ConnectionString);
            connection.Open();
            var hotel = new Hotel(connection, server);
            await hotel.Start();
            await body(hotel);
        }
        finally {
            root.Execute($"DROP DATABASE `{schema}`");
        }
    }

    private sealed class Hotel(MySqlConnection connection, MySqlConnectionStringBuilder server)
    {
        private readonly IReadOnlyList<MigrationScript> _scripts = MigrationScripts.Load();

        public Task Start() => Start(_scripts);

        public void Execute(string sql) => connection.Execute(sql);

        public string[] Applied() => connection.Query<string>("SELECT migration FROM schema_migrations WHERE source = 'applied'").ToArray();

        public int[] Page(string mode, string link) => connection.Query<int>(
            "SELECT po.offer_id FROM catalog_page_offers po JOIN catalog_pages p ON p.id = po.page_id WHERE p.catalog_mode = @mode AND p.link = @link " +
            "ORDER BY po.position, po.offer_id", new { mode, link }).ToArray();

        public string[] SharedPositions() => connection.Query<string>(
            "SELECT CONCAT_WS(' ', p.catalog_mode, p.link, po.position) FROM catalog_page_offers po JOIN catalog_pages p ON p.id = po.page_id " +
            "LEFT JOIN catalog_pages parent ON parent.id = p.parent_id WHERE parent.link = 'wired2' OR p.link = 'configitems' " +
            "GROUP BY p.id, po.position HAVING COUNT(*) > 1").ToArray();

        // Every page and every offer with its place, without the row ids of the pages.
        public string[] Places() => connection.Query<string>(
            "SELECT CONCAT_WS('|', p.catalog_mode, COALESCE(parent.link, parent.caption), COALESCE(p.link, p.caption), p.position, po.position, o.id, o.localization_key) " +
            "FROM catalog_pages p LEFT JOIN catalog_pages parent ON parent.id = p.parent_id LEFT JOIN catalog_page_offers po ON po.page_id = p.id " +
            "LEFT JOIN catalog_offers o ON o.id = po.offer_id").Order(StringComparer.Ordinal).ToArray();

        public void ForgetMigrationsFrom(int number) => connection.Execute("DELETE FROM schema_migrations WHERE migration IN @ids",
            new { ids = _scripts.Where(script => script.Probe == null && MigrationScripts.Number(script.Id) >= number).Select(script => script.Id) });

        public void RemoveOffers(int[] offers, params string[] pages)
        {
            TakeOffPages(offers);
            connection.Execute("DELETE FROM catalog_offers WHERE id IN @offers", new { offers });

            foreach (var link in pages) {
                connection.Execute("UPDATE catalog_pages p JOIN catalog_pages gone ON gone.parent_id = p.parent_id AND gone.position < p.position " +
                                   "SET p.position = p.position - 1 WHERE gone.link = @link; DELETE FROM catalog_pages WHERE link = @link", new { link });
            }
        }

        // The state these releases left: their FreshInstall.sql had the newest offers but no migration list, so migrations 98 and up ran again.
        public Task InstallFreshLike(FreshRelease release)
        {
            RemoveOffers([.. CinematicOffers, 35652, .. TraxPacks, 35631, .. MessageOffers, .. release == FreshRelease.ContextMenu ? PetOffers : []], "wired_cine");
            TakeOffPages(PetOffers);
            var page = release == FreshRelease.ContextMenu ? [.. ContextMenuOffers, .. OctoberOffers] : (int[])[.. ContextMenuOffers, .. PetOffers, .. OctoberOffers];
            connection.Execute("DELETE po FROM catalog_page_offers po JOIN catalog_pages p ON p.id = po.page_id WHERE p.link = 'wired_new'");
            connection.Execute("INSERT INTO catalog_page_offers (page_id, offer_id, position) SELECT p.id, @offer, @position FROM catalog_pages p " +
                               "WHERE p.link = 'wired_new' AND (p.catalog_mode = 'NORMAL' OR @offer NOT IN @WebApiOffers)",
                page.Select((offer, position) => new { offer, position, WebApiOffers }));
            ForgetMigrationsFrom(98);

            return Start(_scripts.Where(script => script.Id != OrderMigration).ToList());
        }

        private void TakeOffPages(int[] offers)
        {
            var pages = connection.Query<int>("SELECT DISTINCT page_id FROM catalog_page_offers WHERE offer_id IN @offers", new { offers }).ToArray();
            connection.Execute("DELETE FROM catalog_page_offers WHERE offer_id IN @offers", new { offers });
            connection.Execute("UPDATE catalog_page_offers po JOIN (SELECT page_id, offer_id, ROW_NUMBER() OVER (PARTITION BY page_id ORDER BY position) - 1 AS place " +
                               "FROM catalog_page_offers) r ON r.page_id = po.page_id AND r.offer_id = po.offer_id SET po.position = r.place WHERE po.page_id IN @pages",
                new { pages });
        }

        private async Task Start(IReadOnlyList<MigrationScript> scripts)
        {
            var configuration = new DatabaseConfiguration
            {
                Hostname = server.Server,
                Port = server.Port,
                Username = server.UserID,
                Password = server.Password,
                Name = server.Database,
                Migrations = new MigrationConfiguration { DumpCommand = string.Empty, Backup = false }
            };

            Assert.True(await new SchemaMigrator(configuration, NullLogger<SchemaMigrator>.Instance, scripts,
                () => File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql"))).Run(MigrationMode.Startup));
        }
    }
}
