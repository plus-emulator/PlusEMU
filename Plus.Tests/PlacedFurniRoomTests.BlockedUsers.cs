using System.Text;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Camera;
using Plus.HabboHotel.Friends;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Chat.Commands;
using Plus.HabboHotel.Rooms.Chat.Commands.User.Fun;
using Plus.HabboHotel.Rooms.Trading;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Blocks;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    private const int BlockingOwnerId = 99;

    [Theory]
    [InlineData(RoomAccess.Open)]
    [InlineData(RoomAccess.Doorbell)]
    [InlineData(RoomAccess.Password)]
    public void ABlockedVisitorIsRefusedAtEveryDoor(RoomAccess access)
    {
        var habbo = LockedRoomVisitor();
        _room.Access = access;
        habbo.Blocks = new([], [BlockingOwnerId]);
        _client.Sent.Clear();

        habbo.PrepareRoom(RoomId, "secret");

        AssertBlockedByOwner(habbo);
    }

    [Fact]
    public void ABlockedVisitorIsRefusedWithoutLoadingTheRoom()
    {
        var habbo = LockedRoomVisitor();
        _room.Access = RoomAccess.Open;
        habbo.Blocks = new([], [BlockingOwnerId]);
        var calls = new List<string>();
        var rooms = Proxy<IRoomManager>((method, _) => { calls.Add(method); return false; });
        habbo.SetHotelServices(TestGameClientManager.Empty, rooms, roomEntry: Entry(), roomData: Proxy<IRoomDataLoader>((_, args) => { args[1] = _room.Data; return true; }));
        _client.Sent.Clear();

        habbo.PrepareRoom(RoomId, "");

        Assert.DoesNotContain(nameof(IRoomManager.TryLoadRoom), calls);
        AssertBlockedByOwner(habbo);
    }

    [Fact]
    public void AnAcceptedDoorbellDoesNotLetABlockedVisitorIn()
    {
        var (visitor, host) = DoorbellRoom();
        visitor.PrepareRoom(RoomId, "");
        visitor.Blocks = new([], [BlockingOwnerId]);
        Doorbell(host).AnswerDoor(_room, host, "visitor", true);
        _client.Sent.Clear();

        GoToFlat(RoomId);

        AssertBlockedByOwner(visitor);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATeleporterOrHopperDoesNotLetABlockedVisitorIn(bool hop)
    {
        var habbo = LockedRoomVisitor();
        habbo.Blocks = new([], [BlockingOwnerId]);

        if (hop) {
            Hop(RoomId);
        }
        else {
            habbo.IsTeleporting = true;
            habbo.TeleportingRoomId = RoomId;
            _client.Sent.Clear();
            habbo.PrepareRoom(RoomId, "");
        }

        Assert.Contains(ServerPacketHeader.CantConnectComposer, _client.Sent);
        Assert.DoesNotContain(ServerPacketHeader.RoomReadyComposer, _client.Sent);
        Assert.Null(habbo.CurrentRoom);
        Assert.False(habbo.IsTeleporting || habbo.IsHopping);
    }

    [Fact]
    public void StaffAndUnblockedVisitorsAndTheBlockerEnter()
    {
        var habbo = LockedRoomVisitor();
        _room.Access = RoomAccess.Open;
        habbo.Access = EditorTestSupport.Access([PermissionKeys.RoomBanOverride]);
        habbo.Blocks = new([], [BlockingOwnerId]);
        habbo.PrepareRoom(RoomId, "");
        Assert.Same(_room, habbo.CurrentRoom);

        habbo.Access = UserAccess.Empty;
        habbo.Blocks = new([BlockingOwnerId], []);
        habbo.PrepareRoom(RoomId, "");
        Assert.Same(_room, habbo.CurrentRoom);
    }

    [Fact]
    public async Task ABlockedUserStaysInTheRoomOfTheBlockerAndIsToldNothing()
    {
        var habbo = LockedRoomVisitor();
        _room.Access = RoomAccess.Open;
        habbo.PrepareRoom(RoomId, "");
        var blocker = new TestClient();
        blocker.SetHabbo(new Habbo { Id = BlockingOwnerId, Username = "host" });
        _client.Sent.Clear();

        await Blocks().Block(blocker, habbo.Id);

        Assert.Empty(_client.Sent);
        Assert.Same(_room, habbo.CurrentRoom);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABlockHidesNothingInTheRoomBecauseTheClientOfTheBlockerDoes(bool viewerBlocked)
    {
        var actor = LegacyRider();
        var seen = Assert.IsType<TestClient>(AddHandTarget().GetClient());
        seen.GetHabbo().Blocks = viewerBlocked ? new([7], []) : new([], [7]);
        var actions = new RoomAvatarActionService(TimeProvider.System, Proxy<IQuestManager>((_, _) => null), Proxy<IRewardTrackManager>((_, _) => null));

        actions.SetTyping(_client, true);
        actions.Dance(_room, _client, 1);
        actor.CarryItem(5);

        Assert.Equal([ServerPacketHeader.UserTypingComposer, ServerPacketHeader.DanceComposer, ServerPacketHeader.CarryObjectComposer], seen.Sent);
    }

    [Fact]
    public void ABlockedUserCanPassAHandItemToTheBlocker()
    {
        var actor = LegacyRider();
        actor.CarryItemId = 7;
        actor.CarryTimer = 20;
        var target = AddHandTarget(actor.X + 1, actor.Y);
        _client.GetHabbo().Blocks = new([], [9]);

        new RoomAvatarActionService(TimeProvider.System, null!, null!).GiveHandItem(_room, _client, 9);

        Assert.Equal((0, 7), (actor.CarryItemId, target.CarryItemId));
    }

    [Fact]
    public void ABlockedUserCanRespectTheBlocker()
    {
        LegacyRider();
        var target = RespectTarget();
        var stats = Assert.IsType<HabboStats>(_client.GetHabbo().HabboStats);
        stats.DailyRespectPoints = 2;
        _client.GetHabbo().Blocks = new([], [9]);

        DeniedPlayerRespectService().Respect(_room, _client, 9);

        Assert.Equal((1, 1), (stats.DailyRespectPoints, Assert.IsType<HabboStats>(target.HabboStats).Respect));
    }

    [Fact]
    public async Task TheFollowCommandLeavesTheRefusalToTheRoom()
    {
        var habbo = LockedRoomVisitor();
        _room.Access = RoomAccess.Open;
        habbo.Blocks = new([], [BlockingOwnerId]);
        var host = new TestClient();
        host.SetHabbo(new Habbo { Id = BlockingOwnerId, Username = "host", CurrentRoom = _room });
        var commands = new CommandManager([new FollowCommand(null!)], Proxy<IGameClientManager>((_, _) => host), _database, _interactionClock,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<CommandManager>.Instance);
        habbo.Access = UserAccess.Create([], [new UserPermissionOverride("command.follow", false)], ["command.follow"]);
        _client.Sent.Clear();

        Assert.True(await commands.Parse(_client, ":follow host"));

        AssertBlockedByOwner(habbo);
    }

    private void AssertBlockedByOwner(Habbo habbo)
    {
        Assert.Equal([ServerPacketHeader.CantConnectComposer, ServerPacketHeader.CloseConnectionComposer], _client.Sent);
        Assert.Equal(5, new FlashIncomingPacket { Buffer = _client.Packets.Last(packet => packet.Header == ServerPacketHeader.CantConnectComposer).Body }.ReadInt());
        Assert.Null(habbo.CurrentRoom);
        Assert.Null(_room.GetRoomUserManager().GetRoomUserByHabbo(habbo.Id));
    }

    private PlayerBlockService Blocks(TestClient? online = null) => new(
        Proxy<IPlayerBlockStore>((_, _) => Task.FromResult(true)), new AccountSessionGate(), Proxy<IGameClientManager>((_, _) => online ?? _client),
        Proxy<IMessengerFriendMutationService>((_, _) => Task.CompletedTask), Proxy<IMessengerPresentationService>((_, _) => null),
        Proxy<IGroupInvitationService>((_, _) => null), Proxy<ITradeRequestService>((_, _) => null), Proxy<IAccessControl>((_, _) => false));
}
