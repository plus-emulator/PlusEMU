using System.Reflection;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Incoming.Marketplace;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Marketplace;
using Plus.HabboHotel.Catalog.Marketplace;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Inventory;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

[Collection("Group purchase")]
public class MarketplacePurchaseTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);

    [Fact]
    public async Task BoughtOfferChargesOnceDeliversAndRecordsTheSale()
    {
        var store = new ClaimStore(Claim());
        var (client, sent) = HabbiconTestSupport.Client(Buyer(credits: 1000));

        await Buy(store).Parse(client, Packet(5));

        Assert.Equal(899, client.GetHabbo().Credits);
        Assert.Equal(900u, Assert.IsType<InventoryComponent>(client.GetHabbo().Inventory).Furniture.GetItem(77)!.Definition.Id);
        Assert.Equal(new[]
        {
            ServerPacketHeader.CreditBalanceComposer, ServerPacketHeader.FurniListNotificationComposer, ServerPacketHeader.PurchaseOKComposer,
            ServerPacketHeader.FurniListAddComposer, ServerPacketHeader.FurniListUpdateComposer, ServerPacketHeader.MarketplaceBuyOfferResultComposer,
        }, sent.Select(message => message.Header));
        Assert.Equal(new byte[] { 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 5 }, sent[^1].Payload);
        Assert.Equal(5, Assert.Single(store.Requests).OfferId);
    }

    [Fact]
    public void NotificationFailureKeepsTheCommittedDeliveryInMemory()
    {
        var store = new ClaimStore(Claim());
        var buyer = Buyer(credits: 1000);
        var (client, _) = HabbiconTestSupport.Client(buyer);
        client.SendCallback = _ => throw new IOException("Transport closed");

        Assert.Throws<IOException>(() => Service(store).Buy(client, 5));

        Assert.Equal(899, buyer.Credits);
        Assert.NotNull(buyer.Inventory!.Furniture.GetItem(77));
        Assert.Single(store.Requests);
    }

    [Fact]
    public async Task ActiveTradingSanctionRejectsDirectPurchaseWithoutClaiming()
    {
        var store = new ClaimStore(Claim());
        var buyer = Buyer(credits: 1000);
        buyer.TradingLockExpiresAt = Now.AddMinutes(1);
        var (client, sent) = HabbiconTestSupport.Client(buyer);
        await Buy(store).Parse(client, Packet(5));
        Assert.Empty(store.Requests);
        Assert.Equal(1000, buyer.Credits);
        Assert.DoesNotContain(ServerPacketHeader.CreditBalanceComposer, sent.Select(message => message.Header));
    }

    [Fact]
    public void ConfiguredExpirationControlsThePurchaseCutoff()
    {
        var store = new ClaimStore(Claim());
        var buyer = Buyer(credits: 1000);
        var (client, _) = HabbiconTestSupport.Client(buyer);
        var policy = new MarketplaceFeePolicy(new TestRoomSettings(new() { ["catalog.marketplace.expiration_hours"] = "168" }));
        Assert.Equal(MarketplacePurchaseOutcome.Bought, Service(store, policy).Buy(client, 5));
        Assert.Equal(Now.AddDays(-7), Assert.Single(store.Requests).ListedBefore);
    }

    [Fact]
    public async Task BuyerWithoutALoadedInventoryClaimsNothing()
    {
        var store = new ClaimStore(Claim());
        var buyer = Buyer(credits: 1000);
        buyer.Inventory = null;
        var (client, sent) = HabbiconTestSupport.Client(buyer);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Buy(store).Parse(client, Packet(5)));

        Assert.Empty(store.Requests);
        Assert.Equal(1000, buyer.Credits);
        Assert.Empty(sent);
    }

    [Theory]
    [InlineData(MarketplacePurchaseRefusal.Sold, MarketplaceBuyResult.OfferGone)]
    [InlineData(MarketplacePurchaseRefusal.Expired, MarketplaceBuyResult.OfferGone)]
    [InlineData(MarketplacePurchaseRefusal.UnknownItem, MarketplaceBuyResult.OfferGone)]
    [InlineData(MarketplacePurchaseRefusal.NotFound, MarketplaceBuyResult.OfferGone)]
    [InlineData(MarketplacePurchaseRefusal.InvalidOffer, MarketplaceBuyResult.OfferGone)]
    [InlineData(MarketplacePurchaseRefusal.InsufficientCredits, MarketplaceBuyResult.NotEnoughCredits)]
    [InlineData(MarketplacePurchaseRefusal.OwnOffer, MarketplaceBuyResult.RefreshOffers)]
    public async Task RefusedOffersChangeNothingAndAnswerWithTheTypedResult(MarketplacePurchaseRefusal refusal, MarketplaceBuyResult result)
    {
        var store = new ClaimStore(refusal);
        var (client, sent) = HabbiconTestSupport.Client(Buyer(credits: 1000));

        await Buy(store).Parse(client, Packet(5));

        Assert.Equal(1000, client.GetHabbo().Credits);
        Assert.Null(Assert.IsType<InventoryComponent>(client.GetHabbo().Inventory).Furniture.GetItem(77));
        Assert.DoesNotContain(ServerPacketHeader.CreditBalanceComposer, sent.Select(message => message.Header));
        Assert.DoesNotContain(ServerPacketHeader.MarketPlaceOffersComposer, sent.Select(message => message.Header));

        var answer = Assert.Single(sent, message => message.Header == ServerPacketHeader.MarketplaceBuyOfferResultComposer);

        Assert.Equal(new byte[] { 0, 0, 0, (byte)result, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 5 }, answer.Payload);
    }

    [Fact]
    public async Task ARolledBackPurchaseKeepsTheOfferListedAndTheSessionOpen()
    {
        var store = new ClaimStore(new MarketplaceCommitFailedException(new InvalidOperationException("rolled back")));
        var (client, sent) = HabbiconTestSupport.Client(Buyer(credits: 1000));

        await Buy(store).Parse(client, Packet(5));

        Assert.Equal(1000, client.GetHabbo().Credits);
        var answer = Assert.Single(sent, message => message.Header == ServerPacketHeader.MarketplaceBuyOfferResultComposer);
        Assert.Equal(new byte[] { 0, 0, 0, (byte)MarketplaceBuyResult.RefreshOffers, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 5 }, answer.Payload);
    }

    [Fact]
    public async Task ATradingLockedBuyerIsNotToldTheOfferIsGone()
    {
        var store = new ClaimStore(Claim());
        var buyer = Buyer(credits: 1000);
        buyer.TradingLockExpiresAt = Now.AddHours(1);
        var (client, sent) = HabbiconTestSupport.Client(buyer);

        await Buy(store).Parse(client, Packet(5));

        Assert.Empty(store.Requests);
        var answer = Assert.Single(sent, message => message.Header == ServerPacketHeader.MarketplaceBuyOfferResultComposer);
        Assert.Equal(new byte[] { 0, 0, 0, (byte)MarketplaceBuyResult.RefreshOffers, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 5 }, answer.Payload);
    }

    [Fact]
    public async Task ASecondBuyOfTheSameOfferIsRefusedAndDeliversNothing()
    {
        var store = new ClaimStore(Claim(), MarketplacePurchaseRefusal.Sold);
        var (client, _) = HabbiconTestSupport.Client(Buyer(credits: 1000));
        var parser = Buy(store);

        await parser.Parse(client, Packet(5));
        await parser.Parse(client, Packet(5));

        Assert.Equal(899, client.GetHabbo().Credits);
        Assert.Equal(2, store.Requests.Count);
    }

    [Fact]
    public async Task ForcedDeliveryFailureChargesNothingAndSendsNothing()
    {
        var store = new ClaimStore(new InvalidOperationException("forced delivery failure"));
        var (client, sent) = HabbiconTestSupport.Client(Buyer(credits: 1000));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Buy(store).Parse(client, Packet(5)));

        Assert.Equal(1000, client.GetHabbo().Credits);
        Assert.Empty(sent);
    }

    [Fact]
    public void RealStoreCommitsTheBuyerChargeWithTheDelivery()
    {
        Dapper.SqlMapper.AddTypeHandler(new Plus.Database.UtcDateTimeOffsetHandler());
        var offer = new System.Data.DataTable();

        foreach (var (name, type) in new[] { ("State", typeof(string)), ("ListedAt", typeof(DateTime)), ("TotalPrice", typeof(int)), ("ExtraData", typeof(string)),
                     ("ItemId", typeof(uint)), ("FurniId", typeof(uint)), ("UserId", typeof(uint)), ("LimitedNumber", typeof(int)), ("LimitedStack", typeof(int)) }) {
            offer.Columns.Add(name, type);
        }

        offer.Rows.Add("1", Now.AddSeconds(-1000).UtcDateTime, 101, "", 900u, 77u, 7u, 0, 0);
        var database = new GroupManagementTests.RecordingDatabase { OfferRows = offer, Scalar = 899 };
        var (client, _) = HabbiconTestSupport.Client(Buyer(credits: 1000));

        Assert.Equal(MarketplacePurchaseOutcome.Bought, Service(new MarketplacePurchaseStore(database)).Buy(client, 5));

        Assert.Equal(899, client.GetHabbo().Credits);
        Assert.Equal(new[] { "commit", "dispose" }, database.Transactions);
        Assert.Single(database.Writes, write => write.Sql.StartsWith("INSERT INTO `items`", StringComparison.Ordinal));
        MarketplaceRedemptionTests.AssertCreditsWritten(database, userId: 8, credits: 899);
    }

    [Fact]
    public void ClosedWalletIsNotOfferedToTheStore()
    {
        var store = new ClaimStore(Claim());
        var habbo = Buyer(credits: 1000);
        typeof(Habbo).GetField("_disconnected", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(habbo, true);
        var (client, sent) = HabbiconTestSupport.Client(habbo);

        Assert.Equal(MarketplacePurchaseOutcome.WalletClosed, Service(store).Buy(client, 5));

        Assert.Empty(store.Requests);
        Assert.Empty(sent);
    }

    [Fact]
    public void BoughtGroupFurniReachesTheInventoryWithItsGroupLook()
    {
        var definition = Definition();
        definition.InteractionType = InteractionType.GuildItem;
        var store = new PreparingStore(new MarketplaceDelivery(77, 900, "0", 0, 0, definition, 5));
        var buyer = Buyer(credits: 1000);
        var (client, sent) = HabbiconTestSupport.Client(buyer);

        Assert.Equal(MarketplacePurchaseOutcome.Bought, Service(store, groups: MarketplaceCancellationDatabaseTests.GroupLook(5)).Buy(client, 5));

        Assert.Equal(5, buyer.Inventory!.Furniture.GetItem(77)!.GroupId);
        var added = new FlashIncomingPacket { Buffer = Assert.Single(sent, message => message.Header == ServerPacketHeader.FurniListAddComposer).Payload };
        Assert.Equal(1, added.ReadInt());
        Assert.Equal(["0", "5", "b01010s21084", "84de00", "9844e7"], Assert.IsType<string[]>(GroupFurniInventoryTests.Entry.Read(added).Strings));
    }

    private sealed class PreparingStore(MarketplaceDelivery delivery) : IMarketplacePurchaseStore
    {
        public MarketplacePurchaseResult Claim(MarketplacePurchaseRequest request) =>
            new(null, new MarketplaceClaimedOffer(101, 55, request.Prepare(delivery), 899));
    }

    private static BuyOfferEvent Buy(IMarketplacePurchaseStore store) => new(Service(store));

    private static MarketplacePurchaseService Service(IMarketplacePurchaseStore store, IMarketplaceFeePolicy? policy = null,
        Plus.HabboHotel.Groups.IGroupManager? groups = null)
    {
        var definitions = new Dictionary<uint, ItemDefinition> { [900] = Definition() };
        var items = CatalogSnapshotTestSupport.Proxy<IItemDataManager>((method, _) => method == "get_Items" ? definitions : throw new InvalidOperationException(method));

        return new MarketplacePurchaseService(store, items, new FixedClock(Now), policy, groups);
    }

    private static MarketplaceClaimedOffer Claim() => new(101, 55, new InventoryItem { Id = 77, OwnerId = 8, Definition = Definition(), ExtraData = FurniObjectData.Empty }, 899);

    private static ItemDefinition Definition() => new() { Id = 900, SpriteId = 55, PublicName = "Probe", ItemName = "probe", Type = ItemType.Floor, AllowTrade = true, AllowMarketplaceSell = true };

    private static Habbo Buyer(int credits) => new() { Id = 8, Username = "buyer", Credits = credits, Inventory = new InventoryComponent { Furniture = new FurnitureInventoryComponent([], []) } };

    private static FlashIncomingPacket Packet(int offerId) => new() { Buffer = new byte[] { 0, 0, 0, (byte)offerId } };

    private sealed class ClaimStore : IMarketplacePurchaseStore
    {
        private readonly Queue<object> _results = new();

        public ClaimStore(params object[] results)
        {
            foreach (var result in results) {
                _results.Enqueue(result);
            }
        }

        public List<MarketplacePurchaseRequest> Requests { get; } = new();

        public MarketplacePurchaseResult Claim(MarketplacePurchaseRequest request)
        {
            Requests.Add(request);
            var next = _results.Count > 0 ? _results.Dequeue() : Refusal(MarketplacePurchaseRefusal.Sold);

            return next switch
            {
                Exception error => throw error,
                MarketplacePurchaseRefusal refusal => Refusal(refusal),
                MarketplaceClaimedOffer offer => new MarketplacePurchaseResult(null, offer),
                _ => throw new InvalidOperationException("unexpected result"),
            };
        }

        private static MarketplacePurchaseResult Refusal(MarketplacePurchaseRefusal refusal) => new(refusal, null);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
