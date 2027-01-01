using Microsoft.Extensions.Logging.Abstractions;
using Plus.Communication.Packets.Incoming.Newcomers;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Newcomers.Gifts;
using Plus.HabboHotel.Users.Newcomers.Guide;
using Xunit;

namespace Plus.Tests;

public sealed class NewcomerGiftServiceTests
{
    private static readonly DateTimeOffset Now = new(2040, 2, 3, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task TheHandlerReadsDayStepAndChoiceOfEveryStep()
    {
        var taken = await Parse(6, 1, 2, 0, 2, 1, 2);

        Assert.Equal([new(1, 2, 0), new(2, 1, 2)], taken);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(4)]
    [InlineData(int.MaxValue)]
    public async Task TheHandlerRefusesAWrongCount(int count) => Assert.Null(await Parse(count, 1, 2, 0, 1));

    [Fact]
    public void TheOfferHoldsEveryGiftTheHotelCanHandOver()
    {
        var world = new World();

        var steps = world.Service.Open(world.Habbo, 2);
        world.Service.Offer(world.Client, steps);

        Assert.Equal([1, 2], steps.Select(step => step.Step));
        Assert.Equal([3], steps[1].Gifts.Select(gift => gift.Id));
        var (header, payload) = Assert.Single(world.Sent);
        Assert.Equal(ServerPacketHeader.NewUserExperienceGiftOfferComposer, header);
        Assert.Equal(new byte[] { 0, 0, 0, 2, 0, 0, 0, 2, 0, 0, 0, 1, 0, 0, 0, 2 }, payload[..16]);
        Assert.Same(steps, world.Habbo.Journey!.Offered);
    }

    [Fact]
    public async Task OnlyAnOfferedGiftIsHandedOverAndOnlyOnce()
    {
        var world = new World();
        await world.Service.Take(world.Client, [new(2, 1, 0)]);
        Assert.Empty(world.Orders);
        world.Service.Offer(world.Client, world.Service.Open(world.Habbo, 2), inWindow: false);
        Assert.Empty(world.Sent);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => world.Service.Take(world.Client, [new(2, 1, 0), new(2, 1, 1), new(2, 2, 7), new(2, 2, -1), new(9, 9, 0)]))));

        var order = Assert.Single(world.Orders);
        Assert.Equal((7, "Newbie", 2, 1, 1), (order.UserId, order.Username, order.Day, order.Step, order.GiftId));
        Assert.Equal("chair", Assert.Single(order.Furni).Definition.ItemName);
        Assert.Equal(2, order.Furni[0].Amount);
        Assert.Equal([2], world.Habbo.Journey!.Offered.Select(step => step.Step));
    }

    [Fact]
    public async Task APetABadgeAndClubAreRead()
    {
        var world = new World();
        world.Service.Offer(world.Client, world.Service.Open(world.Habbo, 2));

        await world.Service.Take(world.Client, [new(2, 2, 0)]);

        var order = Assert.Single(world.Orders);
        Assert.Equal([new(1, "4", "FFFFFF", "Mister Whiskers")], order.Pets);
        Assert.Equal(["BADGE"], order.Badges);
        Assert.Equal(3, order.ClubDays);
        Assert.Equal(["refresh:7"], world.Calls);
    }

    [Fact]
    public async Task AGiftThatCannotBeStoredCanBeOfferedAgain()
    {
        var world = new World { Fails = true };
        world.Service.Offer(world.Client, world.Service.Open(world.Habbo, 2));

        await world.Service.Take(world.Client, [new(2, 1, 0)]);

        Assert.Equal([1, 2], world.Service.Open(world.Habbo, 2).Select(step => step.Step));
        Assert.Equal([1, 2], world.Habbo.Journey!.Offered.Select(step => step.Step));
    }

    private static async Task<NewcomerGiftChoice[]?> Parse(params object[] values)
    {
        NewcomerGiftChoice[]? taken = null;
        var journeys = CatalogSnapshotTestSupport.Proxy<INewcomerJourneyService>((_, arguments) =>
        {
            taken = [.. (IReadOnlyList<NewcomerGiftChoice>)arguments[1]!];

            return Task.CompletedTask;
        });

        await new NewUserExperienceGetGiftsEvent(journeys).Parse(null!, HabbiconTestSupport.Incoming(values));

        return taken;
    }

    private sealed class World : INewcomerGiftStore
    {
        private readonly NewcomerGiftStep[] _steps =
        [
            new(2, 1, [new(1, "a.png", "", [new(NewcomerRewardKind.Furni, "chair", "", "chair", 2)]), new(2, "b.png", "", [new(NewcomerRewardKind.Furni, "chair", "", "chair", 1)])]),
            new(2, 2,
            [
                new(3, "", "", [new(NewcomerRewardKind.Pet, "", "nux.gift.cat", "1 4 FFFFFF Mister Whiskers", 1), new(NewcomerRewardKind.Badge, "", "", "badge", 1), new(NewcomerRewardKind.Club, "", "", "", 3)]),
                new(4, "", "", [new(NewcomerRewardKind.Furni, "gone", "", "not_in_this_hotel", 1)]),
                new(5, "", "", [new(NewcomerRewardKind.Furni, "tele", "", "tele", 1)]),
                new(6, "", "", [new(NewcomerRewardKind.Pet, "", "", "cat", 1)]),
                new(7, "", "", [new(NewcomerRewardKind.Badge, "", "", "UNKNOWN", 1)]),
                new(8, "", "", [new(NewcomerRewardKind.Badge, "", "", "STAFF", 1)]),
                new(9, "", "", [new(NewcomerRewardKind.Club, "", "", "", 0)]),
                new(10, "", "", []),
            ]),
            new(2, 3, [new(11, "", "", [new(NewcomerRewardKind.Furni, "gone", "", "not_in_this_hotel", 1)])]),
        ];

        public bool Fails { get; init; }
        public List<NewcomerGiftOrder> Orders { get; } = [];
        public List<string> Calls { get; } = [];
        public Habbo Habbo { get; } = new() { Id = 7, Username = "Newbie", Access = UserAccess.Empty, Journey = new() { Day = 2 } };
        public GameClient Client { get; }
        public List<(uint Header, byte[] Payload)> Sent { get; }
        public NewcomerGiftService Service { get; }

        public World()
        {
            (Client, Sent) = HabbiconTestSupport.Client(Habbo);
            Service = new(this,
                CatalogSnapshotTestSupport.Proxy<IItemDataManager>((_, arguments) => arguments[0] switch
                {
                    "chair" => new ItemDefinition { ItemName = "chair", ProductType = "s" },
                    "tele" => new ItemDefinition { ItemName = "tele", ProductType = "s", InteractionType = InteractionType.Teleport },
                    _ => null,
                }),
                CatalogSnapshotTestSupport.Proxy<IBadgeManager>((_, _) => new Dictionary<string, BadgeDefinition> { ["BADGE"] = new() { Code = "BADGE" }, ["STAFF"] = new() { Code = "STAFF", RequiredRight = "staff" } }),
                CatalogSnapshotTestSupport.Proxy<IAccessControl>((method, arguments) =>
                {
                    Calls.Add($"{method.ToLowerInvariant()}:{arguments[0]}");

                    return null;
                }),
                new AccountSessionGate(), new FixedTimeProvider(Now), NullLogger<NewcomerGiftService>.Instance);
        }

        public IReadOnlyList<NewcomerGiftStep> Open(int userId, int day) => day == 2 ? _steps : [];

        public NewcomerGrant? Claim(NewcomerGiftOrder order)
        {
            if (Fails) {
                throw new InvalidOperationException("The database is gone.");
            }

            Orders.Add(order);

            return new([], [], [], order.ClubDays);
        }
    }
}
