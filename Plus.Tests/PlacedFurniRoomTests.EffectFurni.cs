using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Incoming.Inventory.AvatarEffect;
using Plus.Communication.Packets.Incoming.Navigator;
using Plus.Communication.Packets.Incoming.Rooms.Avatar;
using Plus.Communication.Packets.Incoming.Rooms.Engine;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Catalog.BuildersClub;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Effects;
using Plus.HabboHotel.Users.Inventory;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

// Effect furni, such as the Gym Trampoline, give their avatar effect while a player stands on them, just like Habbo.
// Each test drives the client packets through the real handlers and the real room tick, and reads what the clients get.
public partial class PlacedFurniRoomTests
{
    private const string Trampoline = "olympics_c16_trampoline";
    private const string Treadmill = "olympics_c16_treadmill";
    private const string CrossTrainer = "olympics_c16_crosstrainer";
    private const string SmileyTrampoline = "smiley_c23_trampoline1";

    // Rule 1.
    [Fact]
    public async Task WalkingOntoATrampolineSendsTheStateThenTheStatusThenTheEffect()
    {
        var trampoline = EffectFurni(10, Trampoline, 2, 1);
        var actor = EffectActor(1, 1);

        await Walk(2, 1);

        Assert.Equal([$"data {Wire(trampoline)} 1", "status 1 mv 2,1,0.8", "effect 1 193"], Story(Tick()));
        Assert.Equal(["status 1 z 0.8"], Story(Tick()));
        Assert.Equal("1", trampoline.LegacyDataString);
        Assert.Equal(193, actor.CurrentEffect);
    }

    // Rule 1: a hand item is hidden in the same tick, before the status.
    [Fact]
    public async Task WalkingOntoATrampolineHidesTheHandItem()
    {
        var trampoline = EffectFurni(10, Trampoline, 2, 1);
        var actor = EffectActor(1, 1);
        actor.CarryItem(5);

        await Walk(2, 1);

        Assert.Equal([$"data {Wire(trampoline)} 1", "carry 1 0", "status 1 mv 2,1,0.8", "effect 1 193"], Story(Tick()));
        Assert.Equal(0, actor.CarryItemId);
    }

    // Rule 2: the CarryObject is always sent, with 0 when there is no hand item.
    [Fact]
    public async Task WalkingOffATrampolineSendsTheStateTheHandItemTheStatusThenNoEffect()
    {
        var trampoline = EffectFurni(10, Trampoline, 2, 1);
        var actor = EffectActor(1, 1);
        await WalkOnto(2, 1);

        await Walk(1, 1);

        Assert.Equal([$"data {Wire(trampoline)} 0", "carry 1 0", "status 1 mv 1,1,0.0", "effect 1 0"], Story(Tick()));
        Assert.Equal(["status 1 z 0.0"], Story(Tick()));
        Assert.Equal("0", trampoline.LegacyDataString);
        Assert.Equal(0, actor.CurrentEffect);
    }

    // Rule 2 and brief item 4: the hidden hand item comes back at walk off, also after more than two minutes on the furni.
    [Fact]
    public async Task AHiddenHandItemComesBackAtWalkOffAfterTwoMinutes()
    {
        var trampoline = EffectFurni(10, Trampoline, 2, 1);
        var actor = EffectActor(1, 1);
        actor.CarryItem(5);
        await WalkOnto(2, 1);

        for (var tick = 0; tick < 270; tick++) {
            Assert.Empty(Story(Tick()));
        }

        await Walk(1, 1);

        Assert.Equal([$"data {Wire(trampoline)} 0", "carry 1 5", "status 1 mv 1,1,0.0", "effect 1 0"], Story(Tick()));
        Assert.Equal(5, actor.CarryItemId);
    }

    // Rule 3: a path may cross the furni, and each crossing is a walk on and a walk off.
    [Fact]
    public async Task APathAcrossATrampolineWalksOnAndOffIt()
    {
        var trampoline = EffectFurni(10, Trampoline, 2, 1);
        EffectActor(1, 1);

        await Walk(3, 1);

        Assert.Equal([$"data {Wire(trampoline)} 1", "status 1 mv 2,1,0.8", "effect 1 193"], Story(Tick()));
        Assert.Equal([$"data {Wire(trampoline)} 0", "carry 1 0", "status 1 mv 3,1,0.0", "effect 1 0"], Story(Tick()));
        Assert.Equal(["status 1 z 0.0"], Story(Tick()));
    }

    // Rule 4: the old furni first, then the new one, then one status and one effect.
    [Fact]
    public async Task AStepFromATrampolineOntoATreadmillSwapsTheStatesAndTheEffect()
    {
        var trampoline = EffectFurni(10, Trampoline, 2, 1);
        var treadmill = EffectFurni(11, Treadmill, 2, 2);
        var actor = EffectActor(1, 1);
        actor.CarryItem(5);
        await WalkOnto(2, 1);

        await Walk(2, 2);

        Assert.Equal([$"data {Wire(trampoline)} 0", "carry 1 5", $"data {Wire(treadmill)} 1", "carry 1 0", "status 1 mv 2,2,0.13", "effect 1 194"],
            Story(Tick()));
        Assert.Equal(194, actor.CurrentEffect);
        Assert.Equal(0, actor.CarryItemId);
    }

    // Rule 4: two furni with the same effect send no AvatarEffect.
    [Fact]
    public async Task AStepBetweenTwoTrampolinesSendsNoEffect()
    {
        var first = EffectFurni(10, Trampoline, 2, 1);
        var second = EffectFurni(11, Trampoline, 2, 2);
        var actor = EffectActor(1, 1);
        await WalkOnto(2, 1);

        await Walk(2, 2);

        Assert.Equal([$"data {Wire(first)} 0", "carry 1 0", $"data {Wire(second)} 1", "status 1 mv 2,2,0.8"], Story(Tick()));
        Assert.Equal(193, actor.CurrentEffect);
    }

    // Rule 5.
    [Fact]
    public async Task StandingOnATrampolineSendsNothingAndKeepsTheBounce()
    {
        var trampoline = EffectFurni(10, Trampoline, 2, 1);
        var actor = EffectActor(1, 1);
        await WalkOnto(2, 1);

        for (var tick = 0; tick < 20; tick++) {
            Assert.Empty(Story(Tick()));
        }

        Assert.Equal("1", trampoline.LegacyDataString);
        Assert.Equal(193, actor.CurrentEffect);
    }

    // Rule 6.
    [Fact]
    public async Task ALateJoinerGetsTheBouncingStateAndTheEffectRightAfterTheFirstStatus()
    {
        var trampoline = EffectFurni(10, Trampoline, 2, 1);
        EffectActor(1, 1);
        await WalkOnto(2, 1);
        var visitor = new TestClient();
        visitor.SetHabbo(new Habbo { Id = 9, Username = "visitor", CurrentRoom = _room, Access = UserAccess.Empty });
        visitor.GetHabbo().IgnoresComponent = new([]);
        Assert.True(_room.GetRoomUserManager().AddAvatarToRoom(visitor));
        visitor.Packets.Clear();

        _room.SendObjects(visitor);

        Assert.Equal((Wire(trampoline), "1"), FirstObject(visitor));
        var story = Story(visitor.Packets);
        var status = Array.FindIndex(story, line => line.StartsWith("status ", StringComparison.Ordinal));
        Assert.True(status >= 0, string.Join(", ", story));
        Assert.Equal("effect 1 193", story.ElementAtOrDefault(status + 1));
    }

    // Rule 7: a double click does nothing, for the owner and for a guest.
    [Fact]
    public async Task UsingATrampolineDoesNothingForTheOwnerOrAGuest()
    {
        var trampoline = EffectFurni(10, Trampoline, 2, 1);
        EffectActor(1, 1);
        var (_, guest) = EffectVisitor(3, 3);
        await WalkOnto(2, 1);
        var use = new UseFurnitureEvent(new FurnitureUseService(new FurnitureUseStore(_database), Proxy<IQuestManager>((_, _) => null)));
        _client.Packets.Clear();
        guest.Packets.Clear();

        await use.Parse(_room, _client, ClientPacket((int)trampoline.Id, 0));
        await use.Parse(_room, guest, ClientPacket((int)trampoline.Id, 0));

        Assert.Empty(Story(_client.Packets.Concat(guest.Packets)));
        Assert.Empty(Story(Tick()));
        Assert.Equal("1", trampoline.LegacyDataString);
    }

    // Rule 8: no CarryObject, the hidden hand item is lost, and no achievement.
    [Fact]
    public async Task PickingUpATrampolineUnderAUserEndsTheEffectOnTheNextTick()
    {
        var trampoline = EffectFurni(10, Trampoline, 2, 1);
        var actor = EffectActor(1, 1);
        var progressed = RecordAchievements();
        actor.CarryItem(5);
        await WalkOnto(2, 1);
        _interactionClock.Now = _interactionClock.Now.AddMinutes(3);
        _client.Packets.Clear();

        await PickupObject().Parse(_client, ClientPacket(0, (int)trampoline.Id));

        Assert.Equal([$"remove {Wire(trampoline)}", "heights"], Story(_client.Packets));
        Assert.Equal(["status 1 z 0.0", "effect 1 0"], Story(Tick()));
        Assert.Empty(Story(Tick()));
        Assert.Equal(0, actor.CarryItemId);
        Assert.Equal(0, actor.CurrentEffect);
        Assert.Empty(progressed);
    }

    // Rule 9: a furni placed under a user only lifts the user. A picked up furni comes back with data 0.
    [Fact]
    public async Task PlacingATrampolineUnderAUserLiftsTheUserWithoutAnEffect()
    {
        var trampoline = EffectFurni(10, Trampoline, 2, 1);
        var actor = EffectActor(1, 1);
        await WalkOnto(2, 1);
        Assert.Equal("1", trampoline.LegacyDataString);
        await PickupObject().Parse(_client, ClientPacket(0, (int)trampoline.Id));
        Tick();
        _client.Packets.Clear();

        await PlaceObject().Parse(_room, _client, ClientPacket($"{trampoline.Id} 2 1 0"));

        Assert.Equal([$"add {Wire(trampoline)} 0", "heights"], Story(_client.Packets));
        Assert.Equal(["status 1 z 0.8"], Story(Tick()));
        Assert.Empty(Story(Tick()));
        Assert.Equal(0, actor.CurrentEffect);
    }

    // Rule 9: a walk off from a furni placed under the user sends only the status. A walk back on is a normal walk on.
    [Fact]
    public async Task WalkingOffATrampolinePlacedUnderTheUserSendsOnlyTheStatus()
    {
        var actor = EffectActor(2, 1);
        var definition = FreshInstallFurni(Trampoline);
        Inventory(new InventoryItem { Id = 10, OwnerId = 7, Definition = definition, ExtraData = new LegacyDataFormat { Data = "0" } });
        await PlaceObject().Parse(_room, _client, ClientPacket("10 2 1 0"));
        var trampoline = _room.GetRoomItemHandler().GetItem(10)!;
        Tick();

        await Walk(1, 1);

        Assert.Equal(["status 1 mv 1,1,0.0"], Story(Tick()));
        Tick();
        Assert.Equal(0, actor.CurrentEffect);

        await Walk(2, 1);

        Assert.Equal([$"data {Wire(trampoline)} 1", "status 1 mv 2,1,0.8", "effect 1 193"], Story(Tick()));
    }

    // Rule 10: the data and the hidden hand item go with the move, the status and the effect follow in the next tick.
    [Fact]
    public async Task MovingATrampolineUnderAUserStartsTheEffectOnTheNextTick()
    {
        var trampoline = EffectFurni(10, Trampoline, 2, 2);
        var actor = EffectActor(2, 1);
        actor.CarryItem(5);
        _client.Packets.Clear();

        await MoveObject().Parse(_room, _client, ClientPacket((int)trampoline.Id, 2, 1, 0));

        Assert.Equal([$"update {Wire(trampoline)} 0", $"data {Wire(trampoline)} 1", "carry 1 0", "heights"], Story(_client.Packets));
        Assert.Equal(["status 1 z 0.8", "effect 1 193"], Story(Tick()));
        Assert.Equal(0, actor.CarryItemId);
    }

    // Rule 11: no CarryObject, the hidden hand item is lost, and no achievement.
    [Fact]
    public async Task MovingATrampolineAwayFromUnderAUserEndsTheEffectOnTheNextTick()
    {
        var trampoline = EffectFurni(10, Trampoline, 2, 1);
        var actor = EffectActor(1, 1);
        var progressed = RecordAchievements();
        actor.CarryItem(5);
        await WalkOnto(2, 1);
        _interactionClock.Now = _interactionClock.Now.AddMinutes(3);
        _client.Packets.Clear();

        await MoveObject().Parse(_room, _client, ClientPacket((int)trampoline.Id, 2, 2, 0));

        Assert.Equal([$"update {Wire(trampoline)} 1", $"data {Wire(trampoline)} 0", "heights"], Story(_client.Packets));
        Assert.Equal(["status 1 z 0.0", "effect 1 0"], Story(Tick()));
        Assert.Equal(0, actor.CarryItemId);

        await Walk(1, 1);
        Assert.Equal(["status 1 mv 1,1,0.0"], Story(Tick()));
        Assert.Empty(progressed);
    }

    // Rule 12.
    [Fact]
    public async Task RotatingATrampolineUnderAUserSendsOnlyTheObjectUpdate()
    {
        var trampoline = EffectFurni(10, Trampoline, 2, 1);
        var actor = EffectActor(1, 1);
        await WalkOnto(2, 1);
        _client.Packets.Clear();

        await MoveObject().Parse(_room, _client, ClientPacket((int)trampoline.Id, 2, 1, 2));

        Assert.Equal([$"update {Wire(trampoline)} 1"], Story(_client.Packets));
        Assert.Empty(Story(Tick()));
        Assert.Equal(193, actor.CurrentEffect);
    }

    // Rule 13: the others get the state, the CarryObject and then the UserRemove. The effect does not come back with the next entry.
    [Fact]
    public async Task LeavingTheRoomOnATrampolineResetsItForTheOthers()
    {
        var trampoline = EffectFurni(10, Trampoline, 2, 1);
        var actor = EffectActor(1, 1);
        var (_, visitor) = EffectVisitor(3, 3);
        var progressed = RecordAchievements();
        actor.CarryItem(5);
        await WalkOnto(2, 1);
        _interactionClock.Now = _interactionClock.Now.AddMinutes(3);
        visitor.Packets.Clear();
        _client.Packets.Clear();

        await new GoToHotelViewEvent().Parse(_room, _client, ClientPacket());

        Assert.Equal([$"data {Wire(trampoline)} 0", "carry 1 0", "leave 1"], Story(visitor.Packets));
        Assert.Empty(Story(_client.Packets));
        Assert.Equal("0", trampoline.LegacyDataString);
        Assert.Equal(0, _client.GetHabbo().Effects!.CurrentEffect);
        Assert.Empty(progressed);
    }

    // Rule 14: the data follows the last step, not the number of users on the furni.
    [Fact]
    public async Task TheStateFollowsTheLastStepNotTheNumberOfUsers()
    {
        _room.RoomBlockingEnabled = true;
        var trampoline = EffectFurni(10, Trampoline, 2, 1);
        var actor = EffectActor(1, 1);
        var (other, visitor) = EffectVisitor(2, 2);
        await Walk(visitor, 2, 1);
        Tick(visitor);
        Tick(visitor);
        Assert.Equal(193, other.CurrentEffect);
        // The only way from (1,1) to (3,1) leads across the trampoline.
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, Furni(30, InteractionType.None, WiredBoxType.None), 2, 0, 0, true, false, false));
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, Furni(31, InteractionType.None, WiredBoxType.None), 2, 2, 0, true, false, false));

        await Walk(3, 1);

        Assert.Equal(["status 1 mv 2,1,0.8", "effect 1 193"], Story(Tick(visitor)));
        Assert.Equal([$"data {Wire(trampoline)} 0", "carry 1 0", "status 1 mv 3,1,0.0", "effect 1 0"], Story(Tick(visitor)));
        Tick(visitor);

        await Walk(visitor, 1, 2);

        Assert.Equal(["status 2 mv 1,2,0.0", "effect 2 0"], Story(Tick(visitor)));
        Assert.Equal(0, actor.CurrentEffect);
        Assert.Equal(0, other.CurrentEffect);
    }

    // Rule 15: a team effect is replaced, and at walk off the effect is 0, not the old one.
    [Fact]
    public async Task AnotherEffectIsReplacedAndDoesNotComeBack()
    {
        EffectFurni(10, Trampoline, 2, 1);
        var actor = EffectActor(1, 1);
        _client.GetHabbo().Effects!.CurrentEffect = 35;

        await Walk(2, 1);
        Assert.Contains("effect 1 193", Story(Tick()));
        Tick();
        await Walk(1, 1);

        Assert.Contains("effect 1 0", Story(Tick()));
        Assert.Equal(0, actor.CurrentEffect);
    }

    // Rule 16: AvatarEffectSelected with -1 or 0 gets no answer while the user is on the furni.
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public async Task TheUserCannotSwitchTheEffectOffOnTheFurni(int selected)
    {
        EffectFurni(10, Trampoline, 2, 1);
        var actor = EffectActor(1, 1);
        await WalkOnto(2, 1);
        _client.Packets.Clear();

        await new AvatarEffectSelectedEvent(new AvatarEffectService(TimeProvider.System)).Parse(_client, ClientPacket(selected));

        Assert.Empty(_client.Packets);
        Assert.Empty(Story(Tick()));
        Assert.Equal(193, actor.CurrentEffect);
    }

    // Rule 17: a dance does not stop at walk on.
    [Fact]
    public async Task ADanceKeepsGoingAtWalkOn()
    {
        EffectFurni(10, Trampoline, 2, 1);
        var actor = EffectActor(1, 1);
        await new DanceEvent(new RoomAvatarActionService(TimeProvider.System, Proxy<IQuestManager>((_, _) => null), Proxy<IRewardTrackManager>((_, _) => null)))
            .Parse(_room, _client, ClientPacket(1));

        await Walk(2, 1);
        var story = Story(Tick());

        Assert.Contains("effect 1 193", story);
        Assert.DoesNotContain(story, line => line.StartsWith("dance ", StringComparison.Ordinal));
        Assert.Equal(1, actor.DanceId);
    }

    // Rule 19: the whole minutes between walk on and walk off. A stay under one minute gives nothing.
    [Theory]
    [InlineData(Trampoline, 234.5, "ACH_Trampolinist", 3)]
    [InlineData(Treadmill, 132, "ACH_Jogger", 2)]
    [InlineData(CrossTrainer, 132, "ACH_CrossTrainer", 2)]
    public async Task TheWholeMinutesOnTheFurniCountForItsAchievementAtWalkOff(string itemName, double seconds, string achievement, int points)
    {
        EffectFurni(10, itemName, 2, 1);
        EffectActor(1, 1);
        var progressed = RecordAchievements();
        await WalkOnto(2, 1);
        _interactionClock.Now = _interactionClock.Now.AddSeconds(59);
        await WalkOnto(1, 1);
        Assert.Empty(progressed);

        await WalkOnto(2, 1);
        _interactionClock.Now = _interactionClock.Now.AddSeconds(seconds);
        await WalkOnto(1, 1);

        Assert.Equal([(achievement, points)], progressed);
    }

    // Rule 19: the other effect furni give no achievement.
    [Fact]
    public async Task ASmileyTrampolineGivesItsEffectButNoAchievement()
    {
        EffectFurni(10, SmileyTrampoline, 2, 1);
        EffectActor(1, 1);
        var progressed = RecordAchievements();
        await WalkOnto(2, 1);
        _interactionClock.Now = _interactionClock.Now.AddMinutes(5);

        await Walk(1, 1);

        Assert.Contains("effect 1 0", Story(Tick()));
        Tick();
        Assert.Empty(progressed);
    }

    [Fact]
    public void TheBuildersClubPlacesEffectFurni()
    {
        Assert.True(BuildersClubService.CanPlace(FreshInstallFurni(Trampoline)));
        Assert.True(BuildersClubService.CanPlace(new ItemDefinition { InteractionType = InteractionType.Effect }));
    }

    private Item EffectFurni(uint id, string itemName, int x, int y)
    {
        var item = new Item { Id = id, OwnerId = 7, UserId = 7, Definition = FreshInstallFurni(itemName), ExtraData = new LegacyDataFormat { Data = "0" } };
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, item, x, y, 0, true, false, false));

        return item;
    }

    private RoomUser EffectActor(int x, int y)
    {
        var actor = ExecutorActor(x, y);
        _client.GetHabbo().Effects!.Init(_client.GetHabbo());
        Tick();

        return actor;
    }

    private (RoomUser User, TestClient Client) EffectVisitor(int x, int y)
    {
        var client = new TestClient();
        client.SetHabbo(new Habbo { Id = 8, Username = "guest", CurrentRoom = _room, Access = UserAccess.Empty });
        var effects = new EffectsComponent(TimeProvider.System);
        effects.Init(client.GetHabbo());
        client.GetHabbo().Effects = effects;
        var user = new RoomUser(8, RoomId, 2, _room, client, TestChatEmotions.Unused, new TestRewardProgress()) { X = x, Y = y };
        user.InternalRoomId = user.VirtualId;
        user.UserId = 8;
        var users = (ConcurrentDictionary<int, RoomUser>)typeof(RoomUserManager).GetField("_users", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(_room.GetRoomUserManager())!;
        Assert.True(users.TryAdd(user.VirtualId, user));
        _room.GetGameMap().Navigation!.Admit(user);
        Tick(client);

        return (user, client);
    }

    private List<(string Group, int Amount)> RecordAchievements()
    {
        var progressed = new List<(string Group, int Amount)>();
        Set("_achievements", new TestRoomAchievements((_, group, amount) => progressed.Add((group, amount))));

        return progressed;
    }

    private Task Walk(int x, int y) => Walk(_client, x, y);

    private static Task Walk(TestClient client, int x, int y)
        => new MoveAvatarEvent(new RoomAvatarActionService(TimeProvider.System, null!, null!)).Parse(client, ClientPacket(x, y));

    // One step: the announce tick and the landing tick.
    private async Task WalkOnto(int x, int y)
    {
        await Walk(x, y);
        Tick();
        Tick();
    }

    private (uint Header, byte[] Body)[] Tick(params TestClient[] others)
    {
        foreach (var other in others) {
            other.Packets.Clear();
        }

        _client.Packets.Clear();
        _client.Sent.Clear();
        _room.ProcessRoom();

        return others.Length == 0 ? [.. _client.Packets] : [.. others[0].Packets];
    }

    private static string Wire(Item item) => BuildersClubItemIds.ToWire(item.Id).ToString(CultureInfo.InvariantCulture);

    // The packets of the effect furni rules, one line each. Other packets are left out.
    private static string[] Story(IEnumerable<(uint Header, byte[] Body)> packets) => [.. packets.Select(Line).OfType<string>()];

    private static string? Line((uint Header, byte[] Body) packet)
    {
        var body = new FlashIncomingPacket { Buffer = packet.Body };

        switch (packet.Header) {
            case ServerPacketHeader.ObjectDataUpdateComposer: {
                    var id = body.ReadString();
                    body.ReadInt();

                    return $"data {id} {body.ReadString()}";
                }
            case ServerPacketHeader.ObjectsDataUpdateComposer:
                return "data batch";
            case ServerPacketHeader.CarryObjectComposer:
                return $"carry {body.ReadInt()} {body.ReadInt()}";
            case ServerPacketHeader.AvatarEffectComposer:
                return $"effect {body.ReadInt()} {body.ReadInt()}";
            case ServerPacketHeader.DanceComposer:
                return $"dance {body.ReadInt()} {body.ReadInt()}";
            case ServerPacketHeader.ObjectUpdateComposer:
                return $"update {FloorObject(body)}";
            case ServerPacketHeader.ObjectAddComposer:
                return $"add {FloorObject(body)}";
            case ServerPacketHeader.ObjectRemoveComposer:
                return $"remove {body.ReadString()}";
            case ServerPacketHeader.HeightMapUpdateComposer:
                return "heights";
            case ServerPacketHeader.UserRemoveComposer:
                return $"leave {body.ReadString()}";
            case ServerPacketHeader.UserUpdateComposer: {
                    var lines = new List<string>();

                    for (var count = body.ReadInt(); count > 0; count--) {
                        var id = body.ReadInt();
                        body.ReadInt();
                        body.ReadInt();
                        var z = body.ReadString();
                        body.ReadInt();
                        body.ReadInt();
                        body.ReadInt();
                        var move = Regex.Match(body.ReadString(), "/mv ([^/]+)/");
                        body.ReadInt();
                        lines.Add(move.Success ? $"status {id} mv {move.Groups[1].Value}" : $"status {id} z {z}");
                    }

                    return string.Join(" | ", lines);
                }
            default:
                return null;
        }
    }

    // A floor object as id and data: id, sprite, x, y, direction, z, height, extra, data format, data.
    private static string FloorObject(FlashIncomingPacket body)
    {
        var id = body.ReadInt();

        for (var field = 0; field < 4; field++) {
            body.ReadInt();
        }

        body.ReadString();
        body.ReadString();
        body.ReadInt();
        body.ReadInt();

        return $"{id} {body.ReadString()}";
    }

    private static (string Id, string Data) FirstObject(TestClient client)
    {
        var objects = client.Packets.First(packet => packet.Header == ServerPacketHeader.ObjectsComposer);
        var body = new FlashIncomingPacket { Buffer = objects.Body };

        for (var owners = body.ReadInt(); owners > 0; owners--) {
            body.ReadInt();
            body.ReadString();
        }

        Assert.True(body.ReadInt() > 0);
        var line = FloorObject(body).Split(' ');

        return (line[0], line[1]);
    }

    // The furni as the fresh install ships it, so the tests use the shipped interaction, modes, effect and height.
    private static ItemDefinition FreshInstallFurni(string itemName)
    {
        var row = File.ReadAllText(HabbiconPacketTests.Repo("Database/FreshInstall.sql")).Split('\n')
            .Single(line => line.StartsWith('(') && line.Contains($",'{itemName}','", StringComparison.Ordinal) && line.Contains(",'s',", StringComparison.Ordinal));
        var cells = Regex.Matches(row, @"'(?:[^'\\]|\\.)*'|NULL|-?[0-9][0-9.e+-]*").Select(match => match.Value.Trim('\'')).ToArray();

        return new()
        {
            Id = uint.Parse(cells[0], CultureInfo.InvariantCulture),
            ItemName = cells[1],
            PublicName = cells[2],
            Type = ItemType.Floor,
            Width = int.Parse(cells[4], CultureInfo.InvariantCulture),
            Length = int.Parse(cells[5], CultureInfo.InvariantCulture),
            Height = double.Parse(cells[6], CultureInfo.InvariantCulture),
            Stackable = cells[7] == "1",
            IsSeat = cells[8] == "1",
            Walkable = cells[9] == "1",
            SpriteId = int.Parse(cells[10], CultureInfo.InvariantCulture),
            InteractionType = ItemDataManager.ReadInteractionType(cells[1], cells[16]),
            InteractionName = cells[16],
            Modes = int.Parse(cells[18], CultureInfo.InvariantCulture),
            EffectId = int.Parse(cells[21], CultureInfo.InvariantCulture),
            Directions = FurnitureDirections.For(cells[1]),
            VendingIds = [],
            AdjustableHeights = []
        };
    }
}
