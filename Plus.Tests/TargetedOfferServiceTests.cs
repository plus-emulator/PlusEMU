using System.Data;
using System.Reflection;
using Microsoft.Extensions.Logging;
using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Incoming;
using Plus.Communication.Packets.Incoming.Catalog;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Catalog;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.Catalog.TargetedOffers;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Inventory;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

public sealed class TargetedOfferServiceTests
{
    private static readonly DateTimeOffset Now = new(2040, 2, 3, 4, 5, 6, TimeSpan.Zero);

    [Fact]
    public void NextSendsTheLowestAvailableOfferWithEveryField()
    {
        var context = Context([Winter(), Offer(5, 50)], [CatalogOffer(30, "chair_offer"), CatalogOffer(50, "lamp_offer")]);

        context.Service.SendNext(context.Client);

        var packet = Single(context, ServerPacketHeader.TargetedOfferComposer);
        Assert.Equal(4, packet.ReadInt());
        Assert.Equal(3, packet.ReadInt());
        Assert.Equal("winter", packet.ReadString());
        Assert.Equal("chair_offer", packet.ReadString());
        Assert.Equal([25, 10, 5, 3, 90], Ints(packet, 5));
        Assert.Equal("Winter deal", packet.ReadString());
        Assert.Equal("Two chairs", packet.ReadString());
        Assert.Equal("targetedoffers/winter.png", packet.ReadString());
        Assert.Equal("targetedoffers/winter_icon.png", packet.ReadString());
        Assert.Equal([0, 0], Ints(packet, 2));
        Assert.False(packet.HasDataRemaining());
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("disabled")]
    [InlineData("club")]
    public void NextSkipsAnOfferWhoseCatalogOfferTheUserCannotBuy(string reason)
    {
        var blocked = CatalogOffer(30, "chair_offer");
        blocked.Enabled = reason != "disabled";
        blocked.ClubLevel = reason == "club" ? 2 : 0;
        var context = Context([Winter(), Offer(5, 50)], reason == "missing" ? [CatalogOffer(50, "lamp_offer")] : [blocked, CatalogOffer(50, "lamp_offer")]);

        context.Service.SendNext(context.Client);

        var packet = Single(context, ServerPacketHeader.TargetedOfferComposer);
        Assert.Equal([0, 5], Ints(packet, 2));
    }

    [Fact]
    public void NextSendsNotFoundWhenNoOfferIsAvailable()
    {
        var context = Context([Offer(5, 50)], []);

        context.Service.SendNext(context.Client);

        Assert.False(Single(context, ServerPacketHeader.TargetedOfferNotFoundComposer).HasDataRemaining());
    }

    [Fact]
    public void AnOfferWithANegativePriceIsNotAvailable()
    {
        var context = Context([Offer(5, 50) with { Price = new(-1, 0, 0) }], [CatalogOffer(50, "lamp_offer")]);

        context.Service.SendNext(context.Client);

        Assert.Single(context.Sent, packet => packet.Header == ServerPacketHeader.TargetedOfferNotFoundComposer);
    }

    [Fact]
    public void ABundleOfferListsItsFurniAsSubProducts()
    {
        var bundle = CatalogOffer(50, "bundle_offer");
        bundle.Products =
        [
            new CatalogProduct { Type = CatalogProductType.Furni, Definition = Definition(1, "bundle_chair") },
            new CatalogProduct { Type = CatalogProductType.Furni, Definition = Definition(2, "bundle_lamp") },
            new CatalogProduct { Type = CatalogProductType.Badge, BadgeCode = "ACH_Bundle" }
        ];
        var context = Context([Offer(5, 50)], [bundle]);

        context.Service.SendNext(context.Client);

        var packet = Single(context, ServerPacketHeader.TargetedOfferComposer);
        SkipToType(packet);
        Assert.Equal([0, 2], Ints(packet, 2));
        Assert.Equal("bundle_chair", packet.ReadString());
        Assert.Equal("bundle_lamp", packet.ReadString());
        Assert.False(packet.HasDataRemaining());
    }

    // The client reads 0 seconds as an offer without end, so a part of a second left still counts as one.
    [Theory]
    [InlineData(null, 0)]
    [InlineData(90_000, 90)]
    [InlineData(400, 1)]
    [InlineData(1_500, 2)]
    public void SecondsLeftCountTheWholeSecondsUntilTheOfferEnds(int? millisecondsLeft, int secondsLeft)
    {
        var expiresAt = millisecondsLeft is { } left ? Now.AddMilliseconds(left) : (DateTimeOffset?)null;
        var context = Context([Offer(5, 50) with { ExpiresAt = expiresAt }], [CatalogOffer(50, "lamp_offer")]);

        context.Service.SendNext(context.Client);

        var packet = Single(context, ServerPacketHeader.TargetedOfferComposer);
        Ints(packet, 2);
        packet.ReadString();
        packet.ReadString();
        Assert.Equal(secondsLeft, Ints(packet, 5)[4]);
    }

    [Fact]
    public void SendAnswersForThatOfferOnly()
    {
        var context = Context([Winter(), Offer(5, 50)], [CatalogOffer(30, "chair_offer"), CatalogOffer(50, "lamp_offer")]);

        context.Service.Send(context.Client, 5);
        context.Service.Send(context.Client, 4);

        Assert.Equal([ServerPacketHeader.TargetedOfferComposer, ServerPacketHeader.TargetedOfferNotFoundComposer], context.Sent.Select(packet => packet.Header));
        Assert.Equal([0, 5], Ints(new FlashIncomingPacket { Buffer = context.Sent[0].Payload }, 2));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(6)]
    public void SaveStateStoresAStateTheClientKnows(int state)
    {
        var context = Context([Winter()], [CatalogOffer(30, "chair_offer")]);

        context.Service.SaveState(context.Client, 3, state);

        Assert.Equal([(42, 3, state)], context.Store.States);
        Assert.Empty(context.Sent);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(7)]
    public void SaveStateIgnoresAStateTheClientDoesNotKnow(int state)
    {
        var context = Context([Winter()], [CatalogOffer(30, "chair_offer")]);

        context.Service.SaveState(context.Client, 3, state);

        Assert.Empty(context.Store.States);
    }

    [Fact]
    public async Task APurchaseSellsTheCatalogOfferAtTheTargetedPriceTimesTheAmount()
    {
        var context = Context([Winter()], [CatalogOffer(30, "chair_offer")]);

        await context.Service.Purchase(context.Client, 3, 2);

        var purchase = Assert.Single(context.Purchases.Calls);
        Assert.Equal(7, purchase.Page.Id);
        Assert.Equal(30, purchase.Offer.Id);
        Assert.Equal(2, purchase.Amount);
        Assert.Equal(new CatalogPrice(50, 20, 5), purchase.Total);
        Assert.Empty(context.Store.Claims);

        var connection = Proxy<IDbConnection>();
        var transaction = Proxy<IDbTransaction>();
        context.Store.ClaimSucceeds = false;
        Assert.False(purchase.Claim(connection, transaction));
        context.Store.ClaimSucceeds = true;
        Assert.True(purchase.Claim(connection, transaction));
        Assert.Equal((connection, transaction, 42, 3, 2, Now), context.Store.Claims[^1]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(4)]
    public async Task APurchaseOutsideOneToWhatIsLeftTakesNothing(int amount)
    {
        var context = Context([Winter()], [CatalogOffer(30, "chair_offer")]);

        await context.Service.Purchase(context.Client, 3, amount);

        Assert.Empty(context.Purchases.Calls);
    }

    // The catalog sells at most 100 items at a time.
    [Theory]
    [InlineData(1, false, 100)]
    [InlineData(3, false, 33)]
    [InlineData(250, false, 1)]
    [InlineData(1, true, 50)]
    public async Task OnePurchaseCreatesNoMoreFurniThanTheCatalogDoes(int amountPerProduct, bool bundle, int most)
    {
        var offer = CatalogOffer(30, "chair_offer");
        var product = new CatalogProduct { Type = CatalogProductType.Furni, Definition = Definition(30, "chair"), Amount = amountPerProduct };
        offer.Products = bundle ? [product, product] : [product];
        var context = Context([Winter() with { PurchaseLimit = 5000, Price = new(1, 0, 0) }], [offer]);

        context.Service.SendNext(context.Client);
        await context.Service.Purchase(context.Client, 3, most + 1);
        Assert.Empty(context.Purchases.Calls);
        Assert.Equal(most, Shown(context));
        await context.Service.Purchase(context.Client, 3, most);

        Assert.Single(context.Purchases.Calls);
    }

    // The client closes an offer that it sold up to the shown limit and keeps the bubble of every other one.
    [Theory]
    [InlineData(100, 5000, true)]
    [InlineData(99, 5000, false)]
    [InlineData(100, 100, false)]
    public async Task AnOfferSoldUpToTheShownLimitComesBackAsItsBubbleWhileMoreIsLeft(int amount, int limit, bool shownAgain)
    {
        var context = Context([Winter() with { TrackingState = 1, Purchased = 0, PurchaseLimit = limit, Price = new(1, 0, 0) }], [CatalogOffer(30, "chair_offer")]);

        await context.Service.Purchase(context.Client, 3, amount);

        if (!shownAgain) {
            Assert.Empty(context.Sent);

            return;
        }

        Assert.Equal([4, 3], Ints(Single(context, ServerPacketHeader.TargetedOfferComposer), 2));
    }

    [Theory]
    [InlineData(CatalogProductType.Badge)]
    [InlineData(CatalogProductType.Effect)]
    [InlineData(CatalogProductType.Bot)]
    [InlineData(CatalogProductType.BuildersClub)]
    public void AnOfferOfAnythingButFurniShowsAsOnePerPurchase(CatalogProductType type)
    {
        var offer = CatalogOffer(30, "other_offer");
        offer.Products = [new CatalogProduct { Type = type, BadgeCode = "ACH_Targeted" }];
        var context = Context([Winter()], [offer]);

        context.Service.SendNext(context.Client);

        Assert.Equal(1, Shown(context));
    }

    [Fact]
    public void ALimitedOfferShowsAsOnePerPurchaseUntilItIsSoldOut()
    {
        var limited = CatalogOffer(30, "limited_offer");
        limited.LimitedStack = 2;
        var context = Context([Winter()], [limited]);

        context.Service.SendNext(context.Client);
        Assert.Equal(1, Shown(context));

        context.Sent.Clear();
        limited.LimitedSells = 2;
        context.Service.SendNext(context.Client);
        Single(context, ServerPacketHeader.TargetedOfferNotFoundComposer);
        Assert.Empty(context.Log.Warnings);
    }

    [Fact]
    public void ABadgeTheUserHasIsNotOffered()
    {
        var offer = CatalogOffer(30, "badge_offer");
        offer.Products = [new CatalogProduct { Type = CatalogProductType.Badge, BadgeCode = "ACH_Targeted" }];
        var context = Context([Winter()], [offer]);
        context.Client.GetHabbo().Inventory = new InventoryComponent { Badges = new(new() { ["ACH_Targeted"] = new("ACH_Targeted", 0) }) };

        context.Service.SendNext(context.Client);

        Single(context, ServerPacketHeader.TargetedOfferNotFoundComposer);
        Assert.Empty(context.Log.Warnings);
    }

    // These need a name, a group, a text or a badge that only the catalog window asks for.
    [Theory]
    [InlineData(CatalogProductType.Pet, InteractionType.None)]
    [InlineData(CatalogProductType.Habbicon, InteractionType.None)]
    [InlineData(CatalogProductType.Furni, InteractionType.GuildItem)]
    [InlineData(CatalogProductType.Furni, InteractionType.GuildGate)]
    [InlineData(CatalogProductType.Furni, InteractionType.GuildForum)]
    [InlineData(CatalogProductType.Furni, InteractionType.Trophy)]
    [InlineData(CatalogProductType.Furni, InteractionType.BadgeDisplay)]
    public async Task AnOfferThatNeedsInputFromTheBuyerIsSkippedAndLoggedOnce(CatalogProductType type, InteractionType interaction)
    {
        var offer = CatalogOffer(30, "input_offer");
        var definition = Definition(30, "input");
        definition.InteractionType = interaction;
        offer.Products = [new CatalogProduct { Type = type, Definition = type == CatalogProductType.Furni ? definition : null }];
        var context = Context([Winter()], [offer]);

        context.Service.SendNext(context.Client);
        context.Service.Send(context.Client, 3);
        await context.Service.Purchase(context.Client, 3, 1);

        Assert.All(context.Sent, packet => Assert.Equal(ServerPacketHeader.TargetedOfferNotFoundComposer, packet.Header));
        Assert.Empty(context.Purchases.Calls);
        Assert.Contains("3", Assert.Single(context.Log.Warnings));
    }

    [Fact]
    public async Task AnOfferWithoutAPriceIsSkippedAndLoggedOnce()
    {
        var context = Context([Winter() with { Price = new(0, 0, 5) }, Offer(5, 50)], [CatalogOffer(30, "chair_offer"), CatalogOffer(50, "lamp_offer")]);

        context.Service.SendNext(context.Client);
        await context.Service.Purchase(context.Client, 3, 1);

        Assert.Equal([0, 5], Ints(Single(context, ServerPacketHeader.TargetedOfferComposer), 2));
        Assert.Empty(context.Purchases.Calls);
        Assert.Contains("3", Assert.Single(context.Log.Warnings));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public void AnOfferWithOnePriceIsShown(int credits, int points)
    {
        var context = Context([Winter() with { Price = new(credits, points, 5) }], [CatalogOffer(30, "chair_offer")]);

        context.Service.SendNext(context.Client);

        Single(context, ServerPacketHeader.TargetedOfferComposer);
    }

    [Fact]
    public async Task AnOfferThatIsNotAvailableIsNotSold()
    {
        var disabled = CatalogOffer(30, "chair_offer");
        disabled.Enabled = false;
        var context = Context([Winter(), Offer(5, 50)], [disabled]);

        await context.Service.Purchase(context.Client, 3, 1);
        await context.Service.Purchase(context.Client, 5, 1);
        await context.Service.Purchase(context.Client, 9, 1);

        Assert.Empty(context.Purchases.Calls);
    }

    [Fact]
    public async Task APriceThatDoesNotFitIsNotSold()
    {
        var context = Context([Winter() with { Price = new(int.MaxValue / 2 + 1, 0, 0) }], [CatalogOffer(30, "chair_offer")]);

        await context.Service.Purchase(context.Client, 3, 2);

        Assert.Empty(context.Purchases.Calls);
    }

    [Fact]
    public async Task HandlersDecodeTheirFieldsBeforeDelegating()
    {
        var offers = new RecordingOffers();
        var (client, _) = HabbiconTestSupport.Client(new Habbo { Id = 42 });

        await new GetNextTargetedOfferEvent(offers).Parse(client, HabbiconTestSupport.Incoming());
        await new GetTargetedOfferEvent(offers).Parse(client, HabbiconTestSupport.Incoming(7));
        await new PurchaseTargetedOfferEvent(offers).Parse(client, HabbiconTestSupport.Incoming(7, 3));
        await new SetTargetedOfferStateEvent(offers).Parse(client, HabbiconTestSupport.Incoming(7, 4));
        await new ShopTargetedOfferViewedEvent(offers).Parse(client, HabbiconTestSupport.Incoming(8, 6));

        Assert.Equal(["next", "send 7", "purchase 7 x3", "state 7 4", "state 8 6"], offers.Calls);
    }

    [Fact]
    public void PacketsUseTheOfficialIds()
    {
        Assert.Equal(196u, Header(typeof(GetNextTargetedOfferEvent)));
        Assert.Equal(1490u, Header(typeof(GetTargetedOfferEvent)));
        Assert.Equal(2951u, Header(typeof(PurchaseTargetedOfferEvent)));
        Assert.Equal(3685u, Header(typeof(SetTargetedOfferStateEvent)));
        Assert.Equal(1648u, Header(typeof(ShopTargetedOfferViewedEvent)));
        Assert.Equal(1753u, new TargetedOfferComposer(Snapshot()).MessageId);
        Assert.Equal(2422u, new TargetedOfferNotFoundComposer().MessageId);
    }

    [Fact]
    public void TheOfferComposerWritesEveryFieldInOrder()
    {
        var packet = new HabbiconTestSupport.RecordingPacket();
        var empty = new HabbiconTestSupport.RecordingPacket();

        new TargetedOfferComposer(Snapshot()).Compose(packet);
        new TargetedOfferNotFoundComposer().Compose(empty);

        Assert.Equal([1, 3, "winter", "chair_offer", 25, 10, 5, 3, 90, "Winter deal", "Two chairs", "a.png", "b.png", 0, 2, "chair_a", "chair_b"],
            packet.Writes);
        Assert.Empty(empty.Writes);
    }

    private static uint Header(Type handler) => (uint)typeof(ClientPacketHeader).GetField(handler.Name)!.GetRawConstantValue()!;

    private static TargetedOfferSnapshot Snapshot() => new(1, 3, "winter", "chair_offer", 25, 10, 5, 3, 90, "Winter deal", "Two chairs",
        "a.png", "b.png", 0, ["chair_a", "chair_b"]);

    private static TargetedOffer Winter() => new(3, "winter", 30, "Winter deal", "Two chairs", "targetedoffers/winter.png",
        "targetedoffers/winter_icon.png", new(25, 10, 5), 4, Now.AddSeconds(90), 4, 1);

    private static TargetedOffer Offer(int id, int catalogOfferId) => new(id, "offer" + id, catalogOfferId, "", "", "", "", new(10, 0, 0), 1, null, 0, 0);

    private static CatalogOffer CatalogOffer(int id, string name) => new()
    {
        Id = id,
        LocalizationKey = name,
        CostCredits = 999,
        Products = [new CatalogProduct { Type = CatalogProductType.Furni, Definition = Definition((uint)id, name) }]
    };

    private static ItemDefinition Definition(uint id, string name) => new() { Id = id, ItemName = name, ProductType = "s", Type = ItemType.Floor };

    private static FlashIncomingPacket Single(TestContext context, uint header)
    {
        var (sent, payload) = Assert.Single(context.Sent);
        Assert.Equal(header, sent);

        return new FlashIncomingPacket { Buffer = payload };
    }

    private static int[] Ints(FlashIncomingPacket packet, int count) => Enumerable.Range(0, count).Select(_ => packet.ReadInt()).ToArray();

    private static int Shown(TestContext context)
    {
        var packet = Single(context, ServerPacketHeader.TargetedOfferComposer);
        Ints(packet, 2);
        packet.ReadString();
        packet.ReadString();

        return Ints(packet, 5)[3];
    }

    private static void SkipToType(FlashIncomingPacket packet)
    {
        Ints(packet, 2);
        packet.ReadString();
        packet.ReadString();
        Ints(packet, 5);

        for (var i = 0; i < 4; i++) {
            packet.ReadString();
        }
    }

    private static T Proxy<T>() where T : class => CatalogSnapshotTestSupport.Proxy<T>((method, _) => throw new InvalidOperationException(method));

    private static TestContext Context(IReadOnlyList<TargetedOffer> offers, IReadOnlyList<CatalogOffer> catalogOffers)
    {
        var page = new CatalogPage { Id = 7, Enabled = true };
        var catalog = CatalogSnapshotTestSupport.Proxy<ICatalogManager>((method, args) =>
        {
            Assert.Equal(nameof(ICatalogManager.TryGetOffer), method);
            var offer = catalogOffers.FirstOrDefault(candidate => candidate.Id == (int)args[0]!);
            args[2] = offer == null ? null : page;
            args[3] = offer;

            return offer != null;
        });
        var store = new FakeStore(offers);
        var purchases = new RecordingPurchases(store);
        var log = new WarningLog();
        var (client, sent) = HabbiconTestSupport.Client(new Habbo { Id = 42, Username = "Dennis" });

        return new(new TargetedOfferService(store, catalog, purchases, new FixedClock(Now), log), client, sent, store, purchases, log);
    }

    private sealed record TestContext(TargetedOfferService Service, GameClient Client, List<(uint Header, byte[] Payload)> Sent, FakeStore Store,
        RecordingPurchases Purchases, WarningLog Log);

    private sealed class FakeStore(IReadOnlyList<TargetedOffer> offers) : ITargetedOfferStore
    {
        public List<(int UserId, int OfferId, int State)> States { get; } = [];
        public List<(IDbConnection, IDbTransaction, int, int, int, DateTimeOffset)> Claims { get; } = [];
        public bool ClaimSucceeds { get; set; } = true;
        public int Sold { get; set; }

        public IReadOnlyList<TargetedOffer> Available(int userId, DateTimeOffset now)
        {
            Assert.Equal((42, Now), (userId, now));

            return offers.Select(offer => offer with { Purchased = offer.Purchased + Sold }).Where(offer => offer.Remaining > 0).ToList();
        }

        public bool SaveState(int userId, int offerId, int trackingState)
        {
            States.Add((userId, offerId, trackingState));

            return true;
        }

        public bool Claim(IDbConnection connection, IDbTransaction transaction, int userId, int offerId, int amount, DateTimeOffset now)
        {
            Claims.Add((connection, transaction, userId, offerId, amount, now));

            return ClaimSucceeds;
        }
    }

    private sealed record TargetedPurchase(CatalogPage Page, CatalogOffer Offer, int Amount, CatalogPrice Total, Func<IDbConnection, IDbTransaction, bool> Claim);

    private sealed class RecordingPurchases(FakeStore store) : ICatalogPurchaseService
    {
        public List<TargetedPurchase> Calls { get; } = [];

        public Task Purchase(GameClient session, CatalogPurchaseRequest request) => throw new NotSupportedException();

        public Task<bool> PurchaseTargeted(GameClient session, CatalogPage page, CatalogOffer offer, int amount, CatalogPrice total,
            Func<IDbConnection, IDbTransaction, bool> claim)
        {
            Calls.Add(new(page, offer, amount, total, claim));
            store.Sold += amount;

            return Task.FromResult(true);
        }
    }

    private sealed class RecordingOffers : ITargetedOfferService
    {
        public List<string> Calls { get; } = [];
        public void SendNext(GameClient session) => Calls.Add("next");
        public void Send(GameClient session, int offerId) => Calls.Add($"send {offerId}");
        public void SaveState(GameClient session, int offerId, int trackingState) => Calls.Add($"state {offerId} {trackingState}");
        public Task Purchase(GameClient session, int offerId, int amount)
        {
            Calls.Add($"purchase {offerId} x{amount}");

            return Task.CompletedTask;
        }
    }

    private sealed class WarningLog : ILogger<TargetedOfferService>
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Assert.Equal(LogLevel.Warning, logLevel);
            Warnings.Add(formatter(state, exception));
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
