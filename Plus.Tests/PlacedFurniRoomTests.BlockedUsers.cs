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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABlockRemovesTheUserOnlyFromARoomOfTheBlocker(bool ownRoom)
    {
        var habbo = LockedRoomVisitor();
        _room.Access = RoomAccess.Open;
        _room.OwnerId = ownRoom ? BlockingOwnerId : 50;
        habbo.PrepareRoom(RoomId, "");
        Assert.Same(_room, habbo.CurrentRoom);
        var blocker = new TestClient();
        blocker.SetHabbo(new Habbo { Id = BlockingOwnerId, Username = "host" });
        _client.Sent.Clear();

        await Blocks().Block(blocker, habbo.Id);

        if (ownRoom) {
            Assert.Equal(ServerPacketHeader.CantConnectComposer, _client.Sent[0]);
            Assert.Equal(ServerPacketHeader.CloseConnectionComposer, _client.Sent[^1]);
            Assert.Null(habbo.CurrentRoom);
            Assert.Null(_room.GetRoomUserManager().GetRoomUserByHabbo(habbo.Id));
        }
        else {
            Assert.Empty(_client.Sent);
            Assert.Same(_room, habbo.CurrentRoom);
        }
    }

    [Fact]
    public async Task ABlockLeavesStaffInTheRoomOfTheBlocker()
    {
        var habbo = LockedRoomVisitor();
        _room.Access = RoomAccess.Open;
        habbo.PrepareRoom(RoomId, "");
        habbo.Access = EditorTestSupport.Access([PermissionKeys.RoomBanOverride]);
        var blocker = new TestClient();
        blocker.SetHabbo(new Habbo { Id = BlockingOwnerId, Username = "host" });
        _client.Sent.Clear();

        await Blocks().Block(blocker, habbo.Id);

        Assert.DoesNotContain(ServerPacketHeader.CantConnectComposer, _client.Sent);
        Assert.Same(_room, habbo.CurrentRoom);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABlockHidesTheActionsOfTheOtherUser(bool viewerBlocked)
    {
        var actor = LegacyRider();
        var viewer = AddHandTarget();
        var seen = Assert.IsType<TestClient>(viewer.GetClient());
        seen.GetHabbo().Blocks = viewerBlocked ? new([7], []) : new([], [7]);
        var quests = Proxy<IQuestManager>((_, _) => null);
        var actions = new RoomAvatarActionService(TimeProvider.System, quests, Proxy<IRewardTrackManager>((_, _) => null));

        actions.SetTyping(_client, true);
        actions.PerformAction(_room, _client, 1);
        actions.Dance(_room, _client, 1);
        actor.CarryItem(5);
        actor.FallAsleep(_room);

        Assert.Empty(seen.Sent);
        Assert.Equal([ServerPacketHeader.UserTypingComposer, ServerPacketHeader.ActionComposer, ServerPacketHeader.DanceComposer,
            ServerPacketHeader.CarryObjectComposer, ServerPacketHeader.SleepComposer], _client.Sent);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APhotoHidesTheActionsOfTheOtherUserAndMarksOnlyWhomThePhotographerBlocked(bool byPhotographer)
    {
        var photographer = LegacyRider();
        var other = AddHandTarget(1, 1, danceId: 2);
        other.CarryItemId = 5;
        other.SetStatus("gst", "sml");
        other.SetStatus("sign", "3");
        var habbo = _client.GetHabbo();

        var open = Photographed();
        habbo.Blocks = byPhotographer ? new([9], []) : new([], [9]);
        var hidden = Photographed();

        Assert.Equal((false, 5, 2, "sml"), (open.Blocked, open.HandItem, open.Dance, open.Gesture));
        Assert.Equal((byPhotographer, 0, 0, ""), (hidden.Blocked, hidden.HandItem, hidden.Dance, hidden.Gesture));
        Assert.False(CameraSnapshotBuilder.Capture(_room, habbo).Users.Single(user => user.RoomIndex == photographer.VirtualId).Blocked);

        CameraSceneUser Photographed() => CameraSnapshotBuilder.Capture(_room, habbo).Users.Single(user => user.RoomIndex == other.VirtualId);
    }

    [Fact]
    public void ASignReachesEveryViewerExceptTheHiddenOne()
    {
        var actor = ExecutorActor(1, 1);
        var viewer = AddHandTarget(2, 2);
        var seen = Assert.IsType<TestClient>(viewer.GetClient());
        seen.GetHabbo().Blocks = new([7], []);
        actor.ShowSign(3, DateTimeOffset.MaxValue);
        seen.Packets.Clear();
        _client.Packets.Clear();

        ExecutorTick();

        Assert.Contains("sign 3", Statuses(_client));
        Assert.NotEmpty(Statuses(seen));
        Assert.DoesNotContain("sign", Statuses(seen));

        static string Statuses(TestClient client) =>
            string.Concat(client.Packets.Where(packet => packet.Header == ServerPacketHeader.UserUpdateComposer).Select(packet => Encoding.UTF8.GetString(packet.Body)));
    }

    [Fact]
    public void AViewerWhoBlockedSomeoneElseSeesTheSign()
    {
        var actor = ExecutorActor(1, 1);
        var seen = Assert.IsType<TestClient>(AddHandTarget(2, 2).GetClient());
        seen.GetHabbo().Blocks = new([8], []);
        actor.ShowSign(3, DateTimeOffset.MaxValue);
        seen.Packets.Clear();

        ExecutorTick();

        Assert.Contains("sign 3", Encoding.UTF8.GetString(Assert.Single(seen.Packets, packet => packet.Header == ServerPacketHeader.UserUpdateComposer).Body));
    }

    [Fact]
    public async Task ABlockAndAnUnblockRefreshTheActionsThatBothUsersSee()
    {
        var owner = _room.OwnerId;
        _room.OwnerId = 50;
        var me = LegacyRider();
        var other = AddHandTarget(1, 1, danceId: 2);
        var otherClient = Assert.IsType<TestClient>(other.GetClient());
        _client.GetHabbo().CurrentRoom = _room;
        me.CarryItemId = 5;
        me.CarryTimer = 20;
        var blocks = Blocks(otherClient);

        await blocks.Block(_client, 9);

        Assert.Equal((other.VirtualId, 0), LastPair(_client, ServerPacketHeader.DanceComposer));
        Assert.Equal((me.VirtualId, 0), LastPair(otherClient, ServerPacketHeader.CarryObjectComposer));

        await blocks.Unblock(_client, 9);

        Assert.Equal((other.VirtualId, 2), LastPair(_client, ServerPacketHeader.DanceComposer));
        Assert.Equal((me.VirtualId, 5), LastPair(otherClient, ServerPacketHeader.CarryObjectComposer));
        _room.OwnerId = owner;

        static (int, int) LastPair(TestClient client, uint header)
        {
            var packet = new FlashIncomingPacket { Buffer = client.Packets.Last(packet => packet.Header == header).Body };

            return (packet.ReadInt(), packet.ReadInt());
        }
    }

    [Fact]
    public void ABlockedUserCannotPassAHandItemToTheBlocker()
    {
        var actor = LegacyRider();
        actor.CarryItemId = 7;
        actor.CarryTimer = 20;
        var target = AddHandTarget(actor.X + 1, actor.Y);
        _client.GetHabbo().Blocks = new([], [9]);

        new RoomAvatarActionService(TimeProvider.System, null!, null!).GiveHandItem(_room, _client, 9);

        Assert.Equal((7, 0), (actor.CarryItemId, target.CarryItemId));
        Assert.Empty(_client.Sent);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABlockStopsRespectInBothDirections(bool byGiver)
    {
        LegacyRider();
        var target = RespectTarget();
        var stats = Assert.IsType<HabboStats>(_client.GetHabbo().HabboStats);
        stats.DailyRespectPoints = 2;
        _client.GetHabbo().Blocks = byGiver ? new([9], []) : new([], [9]);

        DeniedPlayerRespectService().Respect(_room, _client, 9);

        Assert.Equal((2, 0), (stats.DailyRespectPoints, Assert.IsType<HabboStats>(target.HabboStats).Respect));
        Assert.Empty(_client.Sent);
    }

    [Fact]
    public void ABlockStopsPetRespectForAUserDressedAsAPet()
    {
        LegacyRider();
        _client.GetHabbo().HabboStats = RespectStats(2);
        AddHandTarget().GetClient()!.GetHabbo().HabboStats = RespectStats(0);
        _client.GetHabbo().Blocks = new([], [9]);

        DeniedRespectService().Respect(_room, _client, 9);

        Assert.Equal(2, _client.GetHabbo().HabboStats!.DailyPetRespectPoints);
        Assert.Empty(_client.Sent);
    }

    [Fact]
    public async Task OnlyPlayerContactCommandsAreRefusedForABlockedUser()
    {
        var target = AddHandTarget();
        LegacyRider();
        var ran = new List<string>();
        ITargetChatCommand[] list = [new ContactCommand("touch", true, ran), new ContactCommand("staff", false, ran)];
        var commands = new CommandManager(list, Proxy<IGameClientManager>((_, _) => target.GetClient()), _database, _interactionClock,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<CommandManager>.Instance);
        string[] keys = ["command.touch", "command.staff"];
        _client.GetHabbo().Access = UserAccess.Create([], keys.Select(key => new UserPermissionOverride(key, false)), keys);
        _client.GetHabbo().Blocks = new([], [9]);

        Assert.True(await commands.Parse(_client, ":touch target"));
        Assert.True(await commands.Parse(_client, ":staff target"));
        Assert.Equal(["staff"], ran);

        _client.GetHabbo().Blocks = new([9], []);
        Assert.True(await commands.Parse(_client, ":touch target"));
        Assert.Equal(["staff", "touch"], ran);

        ITargetChatCommand[] contact = [new PushCommand(), new PullCommand(), new SuperPushCommand(), new FollowCommand(null!)];
        Assert.All(contact, command => Assert.True(command.IsPlayerContact));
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

    private sealed class ContactCommand(string key, bool contact, List<string> ran) : ITargetChatCommand
    {
        public string Key => key;
        public string Parameters => "%username%";
        public string Description => "";
        public bool MustBeInSameRoom => false;
        public bool IsPlayerContact => contact;

        public Task Execute(GameClient session, Room room, Habbo target, string[] parameters)
        {
            ran.Add(key);

            return Task.CompletedTask;
        }
    }
}
