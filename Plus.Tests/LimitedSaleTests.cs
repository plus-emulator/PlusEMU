using System.Buffers.Binary;
using System.Text;
using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing;
using Plus.Core.Settings;
using Plus.Database;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.Catalog.LimitedSales;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Subscriptions;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Inventory;
using Plus.HabboHotel.Users.Inventory.Badges;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

public sealed class LimitedSaleTests
{
    private const int PageId = 900;
    private const int OfferId = 2000000001;
    private static readonly DateTimeOffset Release = new(2040, 2, 3, 4, 5, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(-1, null, false, LimitedPhase.Waiting)]
    [InlineData(0, null, false, LimitedPhase.Raffle)]
    [InlineData(59, null, false, LimitedPhase.Raffle)]
    [InlineData(60, null, false, LimitedPhase.Drawing)]
    [InlineData(60, null, true, LimitedPhase.Open)]
    [InlineData(60, 120, false, LimitedPhase.Raffle)]
    [InlineData(0, 0, false, LimitedPhase.Open)]
    [InlineData(-1, 0, false, LimitedPhase.Waiting)]
    public void ALimitedOfferWaitsIsRaffledAndIsThenSoldToWhoeverIsFirst(int seconds, int? raffleSeconds, bool isDrawn, LimitedPhase phase) =>
        Assert.Equal(phase, new LimitedRelease(Release, raffleSeconds, isDrawn).PhaseAt(Release.AddSeconds(seconds), 60));

    [Fact]
    public void EveryPlayerHasTheSameChanceInTheDraw()
    {
        const int rounds = 20_000;
        var wins = new int[5];

        for (var round = 0; round < rounds; round++) {
            var order = LimitedSaleService.Shuffle([0, 1, 2, 3, 4]);
            Assert.Equal([0, 1, 2, 3, 4], order.Order());
            wins[order[0]]++;
        }

        Assert.All(wins, count => Assert.InRange(count, rounds / 5 - 400, rounds / 5 + 400));
    }

    [FoundationRuntimeDatabaseFact]
    public Task ADoubleClickIsOneEntryForOnePrice() => Hotel(stack: 1, async hotel =>
    {
        var player = hotel.Join(1);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => hotel.Buy(player))));

        Assert.Equal((70, 70, 1), (player.Habbo.Credits, hotel.Credits(1), hotel.Entries));
        hotel.Connection.Execute("UPDATE user_currencies SET amount = 5 WHERE user_id = 1 AND type = 5");
        player.Habbo.Currencies[5] = 5;
        player.Sent.Clear();
        hotel.Buy(player);
        Assert.Equal([6], player.Errors);
        Assert.Equal((70, 1), (hotel.Credits(1), hotel.Entries));
        Assert.Empty(hotel.Items);
    });

    [FoundationRuntimeDatabaseFact]
    public Task APlayerWhoCannotPayDoesNotTakePart() => Hotel(stack: 1, hotel =>
    {
        var player = hotel.Join(1, credits: 29);

        hotel.Buy(player);

        Assert.Equal((29, 29, 0), (player.Habbo.Credits, hotel.Credits(1), hotel.Entries));
        Assert.Equal([2], player.Errors);
        Assert.Equal(0, player.Count(ServerPacketHeader.LtdRaffleEnteredComposer));

        return Task.CompletedTask;
    });

    [FoundationRuntimeDatabaseFact]
    public Task AFailureBetweenTheEntryAndThePaymentTakesNothing() => Hotel(stack: 1, hotel =>
    {
        var player = hotel.Join(1);
        hotel.Connection.Execute("CREATE TRIGGER crash BEFORE UPDATE ON users FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'crash'");

        hotel.Buy(player);

        Assert.Equal((100, 100, 0), (player.Habbo.Credits, hotel.Credits(1), hotel.Entries));
        Assert.Equal(0, player.Count(ServerPacketHeader.LtdRaffleEnteredComposer));

        return Task.CompletedTask;
    });

    [FoundationRuntimeDatabaseFact]
    public Task TheDrawGivesEverySerialOnceAndPaysTheOthersBack() => Hotel(stack: 3, hotel =>
    {
        var players = Enumerable.Range(1, 6).Select(id => hotel.Join(id)).ToList();
        players.ForEach(hotel.Buy);
        hotel.Leave(5);
        hotel.Leave(6);

        hotel.Sales.Advance();
        Assert.Equal(6, hotel.Entries);

        hotel.Clock.Now = Release.AddSeconds(60);
        hotel.Sales.Advance();
        hotel.Sales.Advance();

        Assert.Equal([1, 2, 3], hotel.Items.Select(item => item.Number).Order());
        Assert.All(hotel.Items, item => Assert.Equal(3, item.Stack));
        var winners = hotel.Items.Select(item => item.UserId).ToHashSet();
        Assert.Equal(3, winners.Count);
        Assert.Equal(0, hotel.Entries);
        Assert.Equal(winners.Order(), hotel.Connection.Query<int>("SELECT user_id FROM user_badges WHERE badge_id = 'LTD'").Order());

        foreach (var id in Enumerable.Range(1, 6)) {
            Assert.Equal(winners.Contains(id) ? (70, 1) : (100, 5), (hotel.Credits(id), hotel.Points(id)));
        }

        foreach (var player in players.Take(4)) {
            var won = winners.Contains(player.Habbo.Id);
            Assert.Equal((won ? 70 : 100, won ? 1 : 5), (player.Habbo.Credits, player.Habbo.Currencies[5]));
            Assert.Equal(won ? [0] : [1], player.Results);
            Assert.Equal(won ? 1 : 0, player.Habbo.Inventory!.Furniture.AllItems.Count());
        }

        Assert.Equal(3, hotel.Connection.QuerySingle<int>("SELECT sold FROM catalog_offer_limited"));

        return Task.CompletedTask;
    });

    [FoundationRuntimeDatabaseFact]
    public Task AHotelThatStopsInTheMiddleHandsOverOnceAfterItsStart() => Hotel(stack: 1, async hotel =>
    {
        var players = Enumerable.Range(1, 3).Select(id => hotel.Join(id)).ToList();
        players.ForEach(hotel.Buy);
        hotel.Connection.Execute("""
            CREATE TRIGGER crash_item BEFORE INSERT ON items FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'crash';
            CREATE TRIGGER crash_wallet BEFORE UPDATE ON users FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'crash';
            """);
        hotel.Clock.Now = Release.AddSeconds(60);
        hotel.Sales.Advance();

        Assert.Equal(3, hotel.Entries);
        Assert.Empty(hotel.Items);
        Assert.All(players, player => Assert.Equal((70, 70), (player.Habbo.Credits, hotel.Credits(player.Habbo.Id))));
        var winner = hotel.Connection.QuerySingle<int>("SELECT user_id FROM catalog_raffle_entries WHERE state = 'won'");

        hotel.Connection.Execute("DROP TRIGGER crash_item; DROP TRIGGER crash_wallet");
        players.ForEach(player => hotel.Leave(player.Habbo.Id));
        await hotel.Restart();
        hotel.Sales.Advance();
        hotel.Sales.Advance();

        Assert.Equal((winner, 1, 1), Assert.Single(hotel.Items));
        Assert.Equal(270, Enumerable.Range(1, 3).Sum(hotel.Credits));
        Assert.Equal(0, hotel.Entries);
    });

    [FoundationRuntimeDatabaseFact]
    public Task APlayerWhoEnteredBeforeARestartStillTakesPart() => Hotel(stack: 1, async hotel =>
    {
        hotel.Buy(hotel.Join(1));
        hotel.Leave(1);
        hotel.Clock.Now = Release.AddHours(5);
        await hotel.Restart();

        hotel.Sales.Advance();

        Assert.Equal((1, 1, 1), Assert.Single(hotel.Items));
    });

    [FoundationRuntimeDatabaseFact]
    public Task AnOfferThatLeavesTheShopPaysEverybodyBack() => Hotel(stack: 1, async hotel =>
    {
        var player = hotel.Join(1);
        hotel.Buy(player);
        hotel.Connection.Execute("DELETE FROM catalog_offers");
        await hotel.Restart();

        hotel.Sales.Advance();

        Assert.Equal((100, 5, 100, 5), (player.Habbo.Credits, player.Habbo.Currencies[5], hotel.Credits(1), hotel.Points(1)));
        Assert.Equal([2], player.Results);
        Assert.Equal(0, hotel.Entries);
        Assert.Empty(hotel.Items);
    });

    [FoundationRuntimeDatabaseFact]
    public Task ASerialThatNobodyWonIsSoldToWhoeverIsFirst() => Hotel(stack: 2, hotel =>
    {
        var (raffled, late, unlucky) = (hotel.Join(1), hotel.Join(2), hotel.Join(3));
        hotel.Buy(raffled);
        hotel.Clock.Now = Release.AddSeconds(60);
        hotel.Buy(late);
        Assert.Equal([12], late.Errors);

        hotel.Sales.Advance();
        hotel.Buy(late);
        hotel.Buy(unlucky);

        Assert.Equal([(1, 1, 2), (2, 2, 2)], hotel.Items.Order());
        Assert.Equal((70, 70, 100), (hotel.Credits(1), hotel.Credits(2), hotel.Credits(3)));
        Assert.Equal((1, 0), (unlucky.Count(ServerPacketHeader.LimitedEditionSoldOutComposer), unlucky.Count(ServerPacketHeader.PurchaseOKComposer)));

        return Task.CompletedTask;
    });

    [FoundationRuntimeDatabaseFact]
    public Task AnOfferIsHiddenUntilItsReleaseAndThenAnnounced() => Hotel(stack: 1, hotel =>
    {
        var player = hotel.Join(1);
        var page = hotel.Catalog.Pages.Single();
        hotel.Clock.Now = Release.AddSeconds(-90);
        hotel.Sales.Advance();

        hotel.Buy(player);
        Assert.Equal((100, 0), (hotel.Credits(1), hotel.Entries));
        Assert.Equal(1, player.Count(ServerPacketHeader.PurchaseNotAllowedComposer));
        Assert.Empty(hotel.Snapshots.CapturePage(page, -1).Offers);
        Assert.Empty(hotel.Snapshots.CaptureIndex(player.Habbo, hotel.Catalog.Pages, CatalogModes.Normal).Roots.Single().OfferIds);
        Assert.Equal(new LimitedOfferNews(90, -1, -1, ""), hotel.Sales.News(player.Habbo));
        Assert.Empty(hotel.Clients.Broadcasts);

        hotel.Clock.Now = Release;
        hotel.Sales.Advance();
        hotel.Sales.Advance();
        Assert.Single(hotel.Snapshots.CapturePage(page, -1).Offers);
        Assert.Equal(new LimitedOfferNews(0, PageId, OfferId, "chair_norja"), hotel.Sales.News(player.Habbo));
        Assert.Equal(ServerPacketHeader.CatalogUpdatedComposer, Assert.Single(hotel.Clients.Broadcasts).MessageId);

        hotel.Clock.Now = Release.AddHours(24);
        Assert.Equal(LimitedOfferNews.None, hotel.Sales.News(player.Habbo));

        return Task.CompletedTask;
    });

    private static Task Hotel(int stack, Func<RaffleHotel, Task> test) => FoundationRuntimeDatabase.Run(async (database, connection) =>
    {
        RentalTestSupport.Migrate(connection);
        RentalTestSupport.Apply(connection, "225_LimitedRaffles.sql");
        RentalTestSupport.Apply(connection, "225_LimitedRaffles.sql");
        var hotel = new RaffleHotel(database, connection, stack);
        await hotel.Restart();
        await test(hotel);
    });

    private sealed record Player(Habbo Habbo, GameClient Client, List<(uint Header, byte[] Payload)> Sent)
    {
        public int Count(uint header) => Packets(header).Count();
        public IEnumerable<int> Errors => Packets(ServerPacketHeader.PurchaseErrorComposer).Select(payload => BinaryPrimitives.ReadInt32BigEndian(payload));
        public IEnumerable<int> Results => Packets(ServerPacketHeader.LtdRaffleResultComposer).Select(payload =>
        {
            Assert.Equal("chair_norja", Encoding.UTF8.GetString(payload, 2, payload.Length - 3));

            return (int)payload[^1];
        });

        private IEnumerable<byte[]> Packets(uint header)
        {
            lock (Sent) {
                return Sent.Where(packet => packet.Header == header).Select(packet => packet.Payload).ToList();
            }
        }
    }

    /// <summary>A shop with one limited chair for 30 credits and 4 diamonds, raffled for one minute after its release.</summary>
    private sealed class RaffleHotel
    {
        private readonly IDatabase _database;
        private readonly IItemDataManager _definitions;
        private CatalogPurchaseService _shop = null!;

        public RaffleHotel(IDatabase database, MySqlConnection connection, int stack)
        {
            (_database, Connection) = (database, connection);
            var chair = RentalTestSupport.Furniture(connection, "chair_norja");
            connection.Execute("""
                SET FOREIGN_KEY_CHECKS = 0;
                DELETE FROM catalog_page_offers;
                DELETE FROM catalog_offer_products;
                DELETE FROM catalog_pages;
                DELETE FROM catalog_offers;
                SET FOREIGN_KEY_CHECKS = 1;
                INSERT IGNORE INTO badge_definitions (code) VALUES ('LTD');
                INSERT INTO catalog_pages (id, caption, layout) VALUES (@PageId, 'Limited', 'default_3x3');
                INSERT INTO catalog_offers (id, localization_key, cost_credits, cost_points, points_type) VALUES (@OfferId, 'limited_chair', 30, 4, 5);
                INSERT INTO catalog_page_offers (page_id, offer_id, position) VALUES (@PageId, @OfferId, 1);
                INSERT INTO catalog_offer_products (offer_id, position, product_type, furniture_id) VALUES (@OfferId, 0, 'furni', @chair);
                INSERT INTO catalog_offer_products (offer_id, position, product_type, badge_code) VALUES (@OfferId, 1, 'badge', 'LTD');
                INSERT INTO catalog_offer_limited (offer_id, stack, sold, released_at) VALUES (@OfferId, @stack, 0, @release);
                """, new { PageId, OfferId, chair, stack, release = Release.UtcDateTime });
            _definitions = new TestWiredDefinitions(() => new Dictionary<uint, ItemDefinition>
            {
                [chair] = new() { Id = chair, ItemName = "chair_norja", Type = ItemType.Floor, ProductType = "s", Width = 1, Length = 1 }
            });
        }

        public MySqlConnection Connection { get; }
        public RentalTestSupport.Clock Clock { get; } = new(Release);
        public SharedTestClients Clients { get; } = new();
        public CatalogManager Catalog { get; private set; } = null!;
        public CatalogSnapshotService Snapshots { get; private set; } = null!;
        public LimitedSaleService Sales { get; private set; } = null!;
        public int Entries => Connection.QuerySingle<int>("SELECT COUNT(*) FROM catalog_raffle_entries");
        public IReadOnlyCollection<(int UserId, int Number, int Stack)> Items => Connection.Query<(int, int, int)>("SELECT user_id, limited_number, limited_stack FROM items").ToList();

        public async Task Restart()
        {
            var settings = CatalogSnapshotTestSupport.Proxy<ISettingsManager>((_, args) => (string)args[0]! switch
            {
                "catalog.enabled" => "1",
                "catalog.limited.raffle_seconds" => "60",
                "catalog.limited.announced_hours" => "24",
                _ => "500"
            });
            var badges = CatalogSnapshotTestSupport.Proxy<IBadgeManager>((method, _) =>
                method == "get_Badges" ? new Dictionary<string, BadgeDefinition> { ["LTD"] = new() { Code = "LTD" } } : null);
            Catalog = new CatalogManager(null!, null!, null!, _database, NullLogger<CatalogManager>.Instance, _definitions, new CatalogOfferTermsStore(_database));
            await Catalog.Start();
            Snapshots = new CatalogSnapshotService(Catalog, Clock);
            var wallet = new ClubRewards(_database, Catalog, null!, settings, null!, Clock, null!);
            Sales = new LimitedSaleService(new LimitedRaffleStore(_database), _database, Catalog, wallet, Clients, new AccountSessionGate(), _definitions, badges, settings, Clock,
                NullLogger<LimitedSaleService>.Instance);
            _shop = new CatalogPurchaseService(Catalog, settings, null!, _definitions, badges, new ItemFactory(), null!, null!, null!, wallet, new TestRewardProgress(), null!, null!, null!,
                CatalogSnapshotTestSupport.Proxy<ICatalogFurniExtraData>((_, _) => ""), null!, Clock, NullLogger<CatalogPurchaseService>.Instance, limitedSales: Sales);
        }

        public Player Join(int id, int credits = 100)
        {
            Connection.Execute("""
                INSERT INTO users (id, username, credits) VALUES (@id, CONCAT('player', @id), @credits);
                INSERT INTO user_currencies (user_id, type, amount) VALUES (@id, 5, 5);
                """, new { id, credits });
            var habbo = new Habbo
            {
                Id = id,
                Username = "player" + id,
                Credits = credits,
                Access = UserAccess.Empty,
                Inventory = new InventoryComponent { Furniture = new([], []), Badges = new(new()) }
            };
            habbo.Currencies[5] = 5;
            var (client, sent) = HabbiconTestSupport.Client(habbo);
            habbo.Client = client;
            Clients.Online[id] = client;

            return new(habbo, client, sent);
        }

        public void Leave(int id) => Clients.Online.Remove(id);

        public void Buy(Player player) => _shop.Purchase(player.Client, new(PageId, OfferId, "", 1));

        public int Credits(int id) => Connection.QuerySingle<int>("SELECT credits FROM users WHERE id = @id", new { id });

        public int Points(int id) => Connection.QuerySingle<int>("SELECT amount FROM user_currencies WHERE user_id = @id AND type = 5", new { id });
    }
}
