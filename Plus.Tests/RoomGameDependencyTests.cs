using System.Reflection;
using Plus.Communication.Packets.Incoming.Rooms.Connection;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Games.Banzai;
using Plus.HabboHotel.Rooms.Games.Teams;
using Plus.HabboHotel.Rooms.Polls;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IdleRoomUsesItsInjectedOwnerAtSixtySixCycles(bool v2)
    {
        var unloaded = new List<uint>();
        Set("_rooms", TestRoomOwners.Create(unloaded.Add));

        if (v2) {
        }

        // An empty room stays loaded for at least 32.5 seconds and is gone after 35.
        _room.IdleTime = 64;
        WithUnavailableRoomGame(() =>
        {
            _room.ProcessRoom();
            Assert.Empty(unloaded);
            _room.ProcessRoom();
        });
        Assert.Equal([RoomId], unloaded);
        Assert.Equal(66, _room.IdleTime);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PromotedIdleRoomKeepsItsInjectedOwnerLoaded(bool v2)
    {
        var unloaded = new List<uint>();
        Set("_rooms", TestRoomOwners.Create(unloaded.Add));

        if (v2) {
        }

        _room.IdleTime = 65;
        var now = _interactionClock.GetUtcNow();
        _room.Promotion = new RoomPromotion("test", "", 1, now, now.AddHours(1), _interactionClock);
        WithUnavailableRoomGame(_room.ProcessRoom);
        Assert.Empty(unloaded);
        Assert.Equal(66, _room.IdleTime);
    }

    [Fact]
    public void FootballUsesInjectedAchievementBeforeItsActionPacket()
    {
        Assert.True(_room.GetRoomUserManager().AddAvatarToRoom(_client));
        var actor = _room.GetRoomUserManager().GetRoomUserByHabbo(7)!;
        var goal = Furni(96, InteractionType.None, WiredBoxType.None);
        goal.Definition.ItemName = "fball_goal_blue";
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(_client, goal, 1, 1, 0, true, false, false));
        var ball = Furni(97, InteractionType.None, WiredBoxType.None);
        ball.SetState(1, 1, 0);
        _client.Sent.Clear();
        var calls = new List<string>();
        Set("_achievements", new TestRoomAchievements((session, group, amount) =>
        {
            Assert.Same(_client, session);
            Assert.Equal(1, amount);
            Assert.Empty(_client.Sent);
            calls.Add(group);
        }));
        WithUnavailableRoomGame(() => _room.OnGoalScored(actor));
        Assert.Equal(["ACH_FootballGoalScored"], calls);
        Assert.Equal([ServerPacketHeader.ActionComposer], _client.Sent);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void BanzaiUsesInjectedAchievementsAfterStrictPlayBoundary(int extraTicks, bool awarded)
    {
        Assert.True(_room.GetRoomUserManager().AddAvatarToRoom(_client));
        var actor = _room.GetRoomUserManager().GetRoomUserByHabbo(7)!;
        _client.GetHabbo().Effects = new(_interactionClock) { CurrentEffect = 35 };
        actor.Team = Team.Blue;
        actor.LockedTilesCount = 4;
        var calls = new List<(string, int)>();
        Set("_achievements", new TestRoomAchievements((session, group, amount) =>
        {
            Assert.Same(_client, session);
            calls.Add((group, amount));
        }));
        var banzai = _room.GetBanzai();
        typeof(BattleBanzai).GetField("_startedAt", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(banzai, _interactionClock.GetUtcNow().AddSeconds(-5).AddTicks(-extraTicks));
        _room.GetGameManager().Points[(int)Team.Blue] = 1;
        WithUnavailableRoomGame(() => banzai.BanzaiEnd(true));
        Assert.Equal(awarded ? [("ACH_BattleBallTilesLocked", 4), ("ACH_BattleBallPlayer", 1), ("ACH_BattleBallWinner", 1)] : [], calls);
    }

    // The server sends the room data right after RoomReady without a client request.
    [Fact]
    public void OpeningARoomSendsItsEntryDataWithoutAClientRequest()
    {
        _room.OwnerId = 7;
        var habbo = _client.GetHabbo();
        habbo.Client = _client;
        habbo.HabboStats = new(0, 0, 0, 0, 0, 0, 0, 0, 0, "");
        var entry = new RecordingRoomEntry();
        habbo.SetHotelServices(TestGameClientManager.Empty, null!, null, entry);
        habbo.SetRoomVisitRecorder(new RecordingEntry([]), TestRoomAchievements.Unused);
        WithUnavailableRoomGame(() => Assert.True(habbo.EnterRoom(_room)));
        Assert.Same(_client, entry.Session);
        Assert.Equal(1, entry.Calls);
        Assert.Equal([ServerPacketHeader.UserNftChatStylesComposer, ServerPacketHeader.RoomReadyComposer, ServerPacketHeader.RoomEntryTileComposer],
            _client.Sent.Take(3));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RoomEntryUsesLoadedAchievementDependencyAfterRecordedVisit(bool owner)
    {
        _room.OwnerId = owner ? 7 : 99;
        var habbo = _client.GetHabbo();
        habbo.Client = _client;
        habbo.HabboStats = new(0, 0, 0, 0, 0, 0, 0, 0, 0, "");
        var events = new List<string>();
        habbo.SetRoomVisitRecorder(new RecordingEntry(events), new TestRoomAchievements((session, group, amount) =>
        {
            Assert.Same(_client, session);
            Assert.Equal("ACH_RoomEntry", group);
            Assert.Equal(1, amount);
            Assert.Equal(["visit"], events);
            Assert.Equal(1, habbo.HabboStats.RoomVisits);
            Assert.Equal(ServerPacketHeader.RoomPropertyComposer, _client.Sent.Last());
            events.Add("achievement");
        }));
        WithUnavailableRoomGame(() => Assert.True(habbo.EnterRoom(_room)));
        Assert.Equal(owner ? ["visit"] : ["visit", "achievement"], events);
        Assert.Equal(owner ? 0 : 1, habbo.HabboStats.RoomVisits);
    }

    // One real entry counts once, however often the client repeats the room entry packet.
    [Fact]
    public void RepeatedGoToFlatFromAnAdmittedUserDoesNotRedoTheEntry()
    {
        _room.OwnerId = 99;
        var habbo = _client.GetHabbo();
        habbo.Client = _client;
        habbo.Look = "hd-180-1";
        habbo.Gender = "M";
        habbo.HabboStats = new(0, 0, 0, 0, 0, 0, 0, 0, 0, "");
        var clock = new EntryClock();
        habbo.Effects = new Plus.HabboHotel.Users.Effects.EffectsComponent(clock);
        var polls = Proxy<IRoomPollService>((method, _) => method == nameof(IRoomPollService.Offer) ? null : throw new InvalidOperationException(method));
        var events = new List<string>();
        var quests = Proxy<IQuestManager>((method, args) =>
        {
            Assert.Equal(nameof(IQuestManager.ProgressUserQuest), method);
            events.Add($"{args[1]}");

            return null;
        });
        habbo.SetHotelServices(TestGameClientManager.Empty, null!, null, new RoomEntryService(quests, clock, polls, EntryWordQuiz));
        habbo.SetRoomVisitRecorder(new RecordingEntry(events), new TestRoomAchievements((_, group, _) => events.Add(group)));
        WithUnavailableRoomGame(() => Assert.True(habbo.EnterRoom(_room)));
        var admitted = _room.GetRoomUserManager().GetRoomUserByHabbo(7);
        Assert.NotNull(admitted);
        _client.Sent.Clear();

        WithUnavailableRoomGame(() =>
        {
            for (var i = 0; i < 3; i++) {
                new GoToFlatEvent().Parse(_client, ClientPacket((int)RoomId)).GetAwaiter().GetResult();
            }
        });

        Assert.Equal(["visit", "ACH_RoomEntry", nameof(QuestType.SocialVisit)], events);
        Assert.Equal(1, habbo.HabboStats.RoomVisits);
        Assert.Empty(_client.Sent);
        Assert.Same(_room, habbo.CurrentRoom);
        Assert.Same(admitted, _room.GetRoomUserManager().GetRoomUserByHabbo(7));
    }

    private sealed class RecordingEntry(List<string> events) : IRoomVisitRecorder
    {
        public void RecordEntry(int userId, uint roomId)
        {
            Assert.Equal(7, userId);
            Assert.Equal(RoomId, roomId);
            events.Add("visit");
        }
    }

    private void WithUnavailableRoomGame(Action action)
    {
        var previous = _gameField.GetValue(null);
        _gameField.SetValue(null, null);

        try {
            action();
        }
        finally {
            _gameField.SetValue(null, previous);
        }
    }
}
