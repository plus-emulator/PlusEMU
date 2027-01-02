using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using Plus.Communication.Packets.Incoming.Navigator;
using Plus.Communication.Packets.Incoming.Rooms.Session;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Rooms.Chat;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Instance;
using Plus.HabboHotel.Rooms.Queue;
using Plus.HabboHotel.Rooms.Raids;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

// A full room keeps a line. Who stands in it is in no room, so every room action of theirs is ignored, also while they watch.
public partial class PlacedFurniRoomTests
{
    private readonly Dictionary<string, string> _queueSettings = [];
    private readonly List<Action> _entries = [];

    [Fact]
    public void AVisitorOfAFullRoomWaitsInTheLine()
    {
        FullRoom();

        var visitor = Knock(20);

        Assert.Null(visitor.GetHabbo().CurrentRoom);
        Assert.Equal([ServerPacketHeader.OpenConnectionComposer, ServerPacketHeader.RoomQueueStatusComposer], visitor.Sent);
        Assert.Equal([(RoomQueueTarget.Visitors, "d", 0), (RoomQueueTarget.Spectators, "d", 0)], Lines(visitor));
    }

    [Theory]
    [InlineData(RoomQueue.EnabledSetting)]
    [InlineData(RoomQueue.MaxWaitingSetting)]
    public void AHotelWithoutTheLineTurnsTheVisitorAway(string setting)
    {
        FullRoom();
        _queueSettings[setting] = "0";

        var visitor = Knock(20);

        Assert.Equal([ServerPacketHeader.CantConnectComposer, ServerPacketHeader.CloseConnectionComposer], visitor.Sent);
        Assert.Equal(1, Int(visitor, ServerPacketHeader.CantConnectComposer));
        Assert.Null(visitor.GetHabbo().QueuePlace);
    }

    [Fact]
    public void AnOlderClientWithoutTheLineIsTurnedAway()
    {
        FullRoom();

        var visitor = Knock(20, isOlder: true);

        Assert.Equal([ServerPacketHeader.CantConnectComposer, ServerPacketHeader.CloseConnectionComposer], visitor.Sent);
        Assert.Equal(1, Int(visitor, ServerPacketHeader.CantConnectComposer));
        Assert.Null(visitor.GetHabbo().QueuePlace);
    }

    [Fact]
    public void AFreePlaceGoesToTheFirstInTheLineAndTheOthersMoveUp()
    {
        FullRoom();
        var first = Knock(20);
        var second = Knock(21);
        Assert.Equal(1, Lines(second)[0].Place);
        second.Packets.Clear();

        FreeAPlace();
        NextTick();

        Assert.Same(_room, first.GetHabbo().CurrentRoom);
        Assert.Null(first.GetHabbo().QueuePlace);
        Assert.NotNull(_room.GetRoomUserManager().GetRoomUserByHabbo(20));
        Assert.Contains(ServerPacketHeader.RoomReadyComposer, first.Sent);
        Assert.Null(second.GetHabbo().CurrentRoom);
        Assert.Equal(0, Lines(second)[0].Place);
    }

    [Fact]
    public void AClubMemberStandsBeforeTheOthersAndSeesBothLines()
    {
        FullRoom();
        var visitor = Knock(20);
        visitor.Packets.Clear();

        var member = Knock(21, PermissionKeys.ClubAccess);
        NextTick();

        Assert.Equal([(RoomQueueTarget.Visitors, "c", 0), (RoomQueueTarget.Visitors, "d", 0), (RoomQueueTarget.Spectators, "c", 0), (RoomQueueTarget.Spectators, "d", 0)], Lines(member));
        Assert.Equal((RoomQueueTarget.Visitors, "d", 1), Lines(visitor)[0]);

        FreeAPlace();
        NextTick();
        Assert.Same(_room, member.GetHabbo().CurrentRoom);
        Assert.Null(visitor.GetHabbo().CurrentRoom);
    }

    [Fact]
    public void ANewcomerDoesNotPassTheLineWhenAPlaceIsFree()
    {
        FullRoom();
        var first = Knock(20);
        FreeAPlace();

        var newcomer = Knock(21);

        Assert.Null(newcomer.GetHabbo().CurrentRoom);
        NextTick();
        Assert.Same(_room, first.GetHabbo().CurrentRoom);
    }

    [Fact]
    public void StaffWhoMayEnterFullRoomsDoNotWait()
    {
        FullRoom();
        Knock(20);

        var staff = Knock(21, PermissionKeys.RoomEnterFull);

        Assert.Same(_room, staff.GetHabbo().CurrentRoom);
        Assert.Null(staff.GetHabbo().QueuePlace);
    }

    [Fact]
    public void TheDoorChecksComeBeforeTheLine()
    {
        FullRoom();
        _room.Access = RoomAccess.Password;
        _room.Password = "secret";

        var visitor = Knock(20);

        Assert.Equal([ServerPacketHeader.OpenConnectionComposer, ServerPacketHeader.GenericErrorComposer, ServerPacketHeader.CloseConnectionComposer], visitor.Sent);
        Assert.Null(visitor.GetHabbo().QueuePlace);
    }

    [Fact]
    public void AFullLineTurnsTheNextVisitorAway()
    {
        FullRoom();
        _queueSettings[RoomQueue.MaxWaitingSetting] = "1";
        Knock(20);

        var visitor = Knock(21);

        Assert.Equal((3, "queue_full"), Refusal(visitor));
        Assert.Equal(ServerPacketHeader.CloseConnectionComposer, visitor.Sent[^1]);
        Assert.Null(visitor.GetHabbo().QueuePlace);
    }

    [Fact]
    public void ASpectatorSeesTheRoomWithoutBeingInIt()
    {
        FullRoom();
        var visitor = Knock(20);
        var inside = Inside().Packets;
        inside.Clear();

        Switch(visitor, RoomQueueTarget.Spectators);

        var sent = visitor.Sent;
        Assert.True(sent.IndexOf(ServerPacketHeader.YouAreSpectatorComposer) < sent.IndexOf(ServerPacketHeader.RoomReadyComposer));
        Assert.Contains(ServerPacketHeader.ObjectsComposer, sent);
        Assert.Contains(ServerPacketHeader.RoomEntryInfoComposer, sent);
        Assert.Null(visitor.GetHabbo().CurrentRoom);
        Assert.Null(_room.GetRoomUserManager().GetRoomUserByHabbo(20));
        Assert.Empty(inside);
        Assert.Equal([(RoomQueueTarget.Visitors, "d", 0)], Lines(visitor));

        visitor.Sent.Clear();
        _room.SendPacket(new UserRemoveComposer(5));
        _room.SendPacket(new UserRemoveComposer(5), true);
        _room.SendChat(receiver => new ChatComposer(1, "hello", 0, 0, receiver));
        Assert.Equal([ServerPacketHeader.UserRemoveComposer, ServerPacketHeader.ChatComposer], visitor.Sent);
    }

    [Fact]
    public void ASpectatorDoesNotReadTheirOwnHiddenWords()
    {
        FullRoom();
        var visitor = Knock(20);
        Switch(visitor, RoomQueueTarget.Spectators);
        visitor.GetHabbo().WordFilter = new(["pumpkin"]);
        _room.WordFilterList = [];
        var speaker = _room.GetRoomUserManager().GetRoomUserByHabbo(Inside().GetHabbo().Id)!;
        typeof(RoomUser).GetField("_chatEmotions", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(speaker, new TestChatEmotions());

        speaker.OnChat(0, "a pumpkin here", false);

        var line = Encoding.UTF8.GetString(Last(visitor, ServerPacketHeader.ChatComposer));
        Assert.DoesNotContain("pumpkin", line);
        Assert.Contains("here", line);
    }

    [Fact]
    public void ASpectatorCanGoBackToTheLineAndKeepsTheirPlace()
    {
        FullRoom();
        var watcher = Knock(20);
        var other = Knock(21);
        Switch(watcher, RoomQueueTarget.Spectators);

        Switch(watcher, RoomQueueTarget.Visitors);
        watcher.Sent.Clear();
        _room.SendPacket(new UserRemoveComposer(5));

        Assert.Empty(watcher.Sent);
        Assert.Equal((RoomQueueTarget.Visitors, "d", 0), Lines(watcher)[0]);
        FreeAPlace();
        NextTick();
        Assert.Same(_room, watcher.GetHabbo().CurrentRoom);
        Assert.Null(other.GetHabbo().CurrentRoom);
    }

    [Fact]
    public void SpectatorsWaitForAFreePlaceToWatch()
    {
        FullRoom();
        _queueSettings[RoomQueue.MaxSpectatorsSetting] = "1";
        var first = Knock(20);
        var second = Knock(21);
        Switch(first, RoomQueueTarget.Spectators);

        Switch(second, RoomQueueTarget.Spectators);

        Assert.DoesNotContain(ServerPacketHeader.YouAreSpectatorComposer, second.Sent);
        Assert.Equal([(RoomQueueTarget.Spectators, "d", 0), (RoomQueueTarget.Visitors, "d", 1)], Lines(second));
        Leave(first);
        NextTick();
        Assert.Contains(ServerPacketHeader.YouAreSpectatorComposer, second.Sent);
    }

    [Fact]
    public void AHotelWithoutSpectatorsOffersOnlyTheLine()
    {
        FullRoom();
        _queueSettings[RoomQueue.MaxSpectatorsSetting] = "0";
        var visitor = Knock(20);

        Switch(visitor, RoomQueueTarget.Spectators);

        Assert.DoesNotContain(ServerPacketHeader.YouAreSpectatorComposer, visitor.Sent);
        Assert.Equal([(RoomQueueTarget.Visitors, "d", 0)], Lines(visitor));
    }

    [Fact]
    public void SwitchingFastDoesNotSendTheRoomEachTime()
    {
        FullRoom();
        var visitor = Knock(20);

        for (var turn = 0; turn < 3; turn++) {
            Switch(visitor, RoomQueueTarget.Spectators);
            Switch(visitor, RoomQueueTarget.Visitors);
        }

        Switch(visitor, RoomQueueTarget.Spectators);
        Assert.Single(visitor.Sent, ServerPacketHeader.ObjectsComposer);
        _interactionClock.Now += TimeSpan.FromSeconds(3);
        NextTick();
        Assert.Equal(2, visitor.Sent.Count(id => id == ServerPacketHeader.ObjectsComposer));
    }

    [Fact]
    public void ASpectatorWhoseTurnItIsEntersTheRoom()
    {
        FullRoom();
        var watcher = Knock(20);
        Switch(watcher, RoomQueueTarget.Spectators);
        watcher.Sent.Clear();

        FreeAPlace();
        NextTick();

        var sent = watcher.Sent;
        Assert.InRange(sent.IndexOf(ServerPacketHeader.YouAreNotSpectatorComposer), 0, sent.IndexOf(ServerPacketHeader.RoomReadyComposer));
        Assert.Same(_room, watcher.GetHabbo().CurrentRoom);
        sent.Clear();
        _room.SendPacket(new UserRemoveComposer(5));
        Assert.Single(sent);
    }

    [Fact]
    public void ABanWhileWaitingEndsTheWait()
    {
        FullRoom();
        var visitor = Knock(20);
        _room.GetBans().LoadPrepared([new RoomBan(20, DateTimeOffset.UtcNow.AddHours(1))]);

        FreeAPlace();
        NextTick();

        Assert.Equal(4, Int(visitor, ServerPacketHeader.CantConnectComposer));
        Assert.Equal(ServerPacketHeader.CloseConnectionComposer, visitor.Sent[^1]);
        Assert.Null(visitor.GetHabbo().CurrentRoom);
        Assert.Null(visitor.GetHabbo().QueuePlace);
        Assert.False(_room.Queue!.HasWaiting);
    }

    [Fact]
    public void ANewPasswordIsAskedAgainWhenItIsTheTurnOfAVisitor()
    {
        FullRoom();
        var refused = Knock(20);
        var next = Knock(21);
        _room.Access = RoomAccess.Password;
        _room.Password = "secret";

        FreeAPlace();
        NextTick();

        Assert.Equal((3, "generic"), Refusal(refused));
        Assert.Null(refused.GetHabbo().CurrentRoom);
        NextTick();
        Assert.Equal((3, "generic"), Refusal(next));
    }

    [Fact]
    public async Task TheHotelViewEndsTheWait()
    {
        FullRoom();
        var visitor = Knock(20);

        await new GoToHotelViewEvent().Parse(visitor, ClientPacket());

        Assert.Equal(ServerPacketHeader.CloseConnectionComposer, visitor.Sent[^1]);
        Assert.Null(visitor.GetHabbo().QueuePlace);
        Assert.False(_room.Queue!.HasWaiting);
    }

    [Fact]
    public void ADisconnectEndsTheWaitAndTheWatching()
    {
        FullRoom();
        var visitor = Knock(20);
        Switch(visitor, RoomQueueTarget.Spectators);

        visitor.GetHabbo().Dispose();

        Assert.False(_room.Queue!.HasWaiting);
        Assert.Empty(_room.Queue.Spectators);
    }

    [Fact]
    public void GoingToAnotherRoomEndsTheWait()
    {
        FullRoom();
        var visitor = Knock(20);

        visitor.GetHabbo().PrepareRoom(RoomId + 1, "");

        Assert.Null(visitor.GetHabbo().QueuePlace);
        Assert.False(_room.Queue!.HasWaiting);
    }

    [Fact]
    public void OpeningTheSameRoomAgainKeepsThePlace()
    {
        FullRoom();
        var first = Knock(20);
        Knock(21);
        first.Packets.Clear();

        first.GetHabbo().PrepareRoom(RoomId, "");

        Assert.Equal((RoomQueueTarget.Visitors, "d", 0), Lines(first)[0]);
    }

    [Fact]
    public void AClosedRoomTellsTheWholeLine()
    {
        FullRoom();
        var visitor = Knock(20);
        var watcher = Knock(21);
        Switch(watcher, RoomQueueTarget.Spectators);

        _room.Queue!.Close();

        Assert.All([visitor, watcher], client =>
        {
            Assert.Equal((3, "na"), Refusal(client));
            Assert.Equal(ServerPacketHeader.CloseConnectionComposer, client.Sent[^1]);
            Assert.Null(client.GetHabbo().QueuePlace);
        });
        Assert.Empty(_room.Queue.Spectators);
    }

    [Fact]
    public void APlayerWhoLeavesRightBeforeTheirTurnDoesNotEnter()
    {
        FullRoom();
        var visitor = Knock(20);
        FreeAPlace();
        _room.Queue!.Cycle();

        Assert.True(visitor.GetHabbo().LeaveQueue());
        RunEntries();
        NextTick();

        Assert.Null(visitor.GetHabbo().CurrentRoom);
        Assert.Null(_room.GetRoomUserManager().GetRoomUserByHabbo(20));
        Assert.Same(_room, Knock(21).GetHabbo().CurrentRoom);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task AnUnknownLineIsIgnored(int target)
    {
        FullRoom();
        var visitor = Knock(20);
        visitor.Sent.Clear();

        await new ChangeQueueEvent().Parse(visitor, ClientPacket(target));

        Assert.Empty(visitor.Sent);
    }

    private TestClient Inside() => Assert.IsType<TestClient>(_room.GetRoomUserManager().GetRoomUserByHabbo(10)!.GetClient());

    private void FullRoom()
    {
        _room.OwnerId = 99;
        _room.UsersMax = 1;
        _room.UsersWithRights = [];
        _room.SetBans(new BansComponent(_room, Proxy<IRoomBanStore>((_, _) => null), TimeProvider.System, []));
        _room.SetQueue(new RoomQueue(_room, Entry(), new TestRoomSettings(_queueSettings), _interactionClock, _entries.Add));
        Assert.Same(_room, Knock(10).GetHabbo().CurrentRoom);
    }

    private TestClient Knock(int id, params string[] rights) => Knock(id, null, rights);

    private TestClient Knock(int id, bool isOlder) => Knock(id, null, [], isOlder: isOlder);

    private TestClient Knock(int id, IRaidProtectionService? raids, string[] rights, DateTimeOffset? createdAt = null, bool isOlder = false)
    {
        var client = new TestClient { IsOlderClient = isOlder };
        var habbo = new Habbo { Id = id, Username = $"player{id}", Client = client, Access = rights.Length == 0 ? UserAccess.Empty : EditorTestSupport.Access(rights), AccountCreatedAt = createdAt };
        client.SetHabbo(habbo);
        habbo.SetHotelServices(TestGameClientManager.Empty, Proxy<IRoomManager>((_, args) =>
        {
            args[1] = _room;

            return (uint)args[0]! == RoomId;
        }), roomEntry: Entry(), raids: raids);
        habbo.SetRoomVisitRecorder(Proxy<IRoomVisitRecorder>((_, _) => null), TestItemRuntime.Achievements);
        habbo.PrepareRoom(RoomId, "");

        return client;
    }

    private void FreeAPlace() => _room.GetRoomUserManager().RemoveUserFromRoom(Inside(), false);

    private void NextTick()
    {
        _room.Queue!.Cycle();
        RunEntries();
        _room.Queue.Cycle();
        RunEntries();
    }

    private void RunEntries()
    {
        var entries = _entries.ToArray();
        _entries.Clear();

        foreach (var entry in entries) {
            entry();
        }
    }

    private static void Switch(TestClient client, RoomQueueTarget target) =>
        new ChangeQueueEvent().Parse(client, ClientPacket((int)target)).GetAwaiter().GetResult();

    private static void Leave(TestClient client) => Assert.True(client.GetHabbo().LeaveQueue());

    private static byte[] Last(TestClient client, uint header) => client.Packets.Last(packet => packet.Header == header).Body;

    private static int Int(TestClient client, uint header) => BinaryPrimitives.ReadInt32BigEndian(Last(client, header));

    private static (int Reason, string Text) Refusal(TestClient client)
    {
        var body = Last(client, ServerPacketHeader.CantConnectComposer);

        return (BinaryPrimitives.ReadInt32BigEndian(body), Encoding.UTF8.GetString(body.AsSpan(6, BinaryPrimitives.ReadInt16BigEndian(body.AsSpan(4)))));
    }

    private static List<(RoomQueueTarget Target, string Name, int Place)> Lines(TestClient client)
    {
        var body = Last(client, ServerPacketHeader.RoomQueueStatusComposer);
        var at = 0;
        Assert.Equal((int)RoomId, Next());
        var lines = new List<(RoomQueueTarget, string, int)>();

        for (var sets = Next(); sets > 0; sets--) {
            Text();
            var target = (RoomQueueTarget)Next();

            for (var queues = Next(); queues > 0; queues--) {
                lines.Add((target, Text(), Next()));
            }
        }

        Assert.Equal(body.Length, at);

        return lines;

        int Next()
        {
            at += 4;

            return BinaryPrimitives.ReadInt32BigEndian(body.AsSpan(at - 4));
        }

        string Text()
        {
            var length = BinaryPrimitives.ReadInt16BigEndian(body.AsSpan(at));
            at += 2 + length;

            return Encoding.UTF8.GetString(body, at - length, length);
        }
    }
}
