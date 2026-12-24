using System.Buffers.Binary;
using Plus.Communication.Packets.Incoming.Rooms.Engine;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Modern;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Items.Wired.Variables;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.AI.Speech;
using Xunit;

namespace Plus.Tests;

// Give Effect to User: when the room sees the effect, what hides it, and how the conditions and variables read it.
public partial class PlacedFurniRoomTests
{
    [Fact]
    public async Task AWiredEffectGoesOutOnTheNextRoomTickAfterTheStatusUpdate()
    {
        var (_, _, visitor, _, _) = CinematicRoom();
        await CineStack(0, "fx", (GiveUserEffect, [5, 0]));

        Say(visitor, "fx");
        Assert.Empty(EffectsSent());

        visitor.UpdateNeeded = true;
        var tick = Tick();
        var status = Array.FindIndex(tick, packet => packet.Header == ServerPacketHeader.UserUpdateComposer);
        var effect = Array.FindIndex(tick, packet => packet.Header == ServerPacketHeader.AvatarEffectComposer);
        Assert.True(status >= 0 && status < effect);
        Assert.Equal([(visitor.VirtualId, 5)], EffectsSent());

        Say(visitor, "fx");
        Tick();
        Assert.Empty(EffectsSent());
    }

    [Fact]
    public async Task NoneShowsTheUsersOwnEffectAgain()
    {
        var (_, _, visitor, _, _) = CinematicRoom();
        await CineStack(0, "fx", (GiveUserEffect, [5, 0]));
        await CineStack(1, "none", (GiveUserEffect, [0, 0]));
        visitor.ApplyEffect(12);

        Say(visitor, "fx");
        Tick();
        Assert.Equal([(visitor.VirtualId, 5)], EffectsSent());

        _client.Packets.Clear();
        visitor.ApplyEffect(55);
        Assert.Empty(EffectsSent());

        Say(visitor, "none");
        Tick();
        Assert.Equal([(visitor.VirtualId, 55)], EffectsSent());
        Assert.Equal((0, 55), (visitor.WiredEffect, visitor.VisibleEffect));
    }

    [Theory]
    [InlineData(28)]
    [InlineData(29)]
    [InlineData(30)]
    public void WaterHidesTheWiredEffectUntilTheUserLeavesIt(int water)
    {
        var (_, _, visitor, _, _) = CinematicRoom();
        visitor.SetWiredEffect(5);
        Tick();
        _client.Packets.Clear();

        visitor.ApplyEffect(water);
        Assert.Equal([(visitor.VirtualId, water)], EffectsSent());

        visitor.SetWiredEffect(7);
        Tick();
        Assert.Empty(EffectsSent());

        visitor.ApplyEffect(-1);
        Assert.Equal([(visitor.VirtualId, 7)], EffectsSent());
    }

    [Fact]
    public void AWiredFreezeAndATeleportGlowHideTheWiredEffect()
    {
        var (_, _, visitor, _, _) = CinematicRoom();
        visitor.SetWiredEffect(5);
        Tick();

        WiredAvatarState.For(_room).FreezeUser(visitor, 218, false);
        Tick();
        Assert.Equal([(visitor.VirtualId, 218)], EffectsSent());

        WiredAvatarState.For(_room).Thaw(visitor);
        Tick();
        Assert.Equal([(visitor.VirtualId, 5)], EffectsSent());

        _client.Packets.Clear();
        var end = WiredTemporaryEffects.For(_room).Acquire(visitor, () => visitor.CurrentEffect, visitor.ApplyEffect, () => true);
        Assert.Equal([(visitor.VirtualId, 4)], EffectsSent());

        _client.Packets.Clear();
        end();
        Assert.Equal([(visitor.VirtualId, 5)], EffectsSent());
    }

    [Fact]
    public async Task AFurniGivesItsEffectAndSeveralGiveOneOfThem()
    {
        var (_, _, visitor, _, _) = CinematicRoom();
        FxFurni(FxWater, 194);
        FxFurni(FxWater + 10, 195, 3, 2);
        await CineStack(0, "fx", (GiveUserEffect, [9, 1], [FxWater, FxWater + 10]));
        var seen = new HashSet<int>();

        for (var run = 0; run < 60; run++) {
            Say(visitor, "fx");
            seen.Add(visitor.WiredEffect);
        }

        Assert.Equal([194, 195], seen.Order());
    }

    [Fact]
    public void ABotGetsTheEffectAndALateVisitorSeesItButAPetGetsNone()
    {
        PrepareTwoUsers();
        var speech = new List<RandomSpeech>();
        var bot = _room.GetRoomUserManager().DeployBot(new(1, RoomId, "generic", "stand", "Robbie", "", "hr-100", 2, 2, 0, 6, 0, 0, 0, 0, ref speech, "M", 0,
            7, false, 7, false, 0), null!);
        var pet = _room.GetRoomUserManager().DeployBot(new(80, RoomId, "pet", "freeroam", "Rex", "", "hr-100", 1, 2, 0, 0, 0, 0, 0, 0, ref speech, "M", 0,
            7, false, 7, false, 0), new Pet(80, 7, RoomId, "Rex", 0, "0", "ffffff", 0, 100, 100, 0, DateTimeOffset.UnixEpoch, 2, 2, 0, 0, 0, 0, 0, "", "owner"));

        Assert.True(bot.SetWiredEffect(5));
        Assert.False(pet.SetWiredEffect(5));
        Tick();
        Assert.Equal([(bot.VirtualId, 5)], EffectsSent());

        _client.Packets.Clear();
        _room.SendObjects(_client);
        Assert.Equal([(bot.VirtualId, 5)], EffectsSent());
    }

    [Fact]
    public void LeavingTheRoomEndsTheWiredEffect()
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        visitor.SetWiredEffect(5);
        _room.GetRoomUserManager().RemoveUserFromRoom(visitorClient, true, false);

        visitorClient.GetHabbo().CurrentRoom = _room;
        Assert.True(_room.GetRoomUserManager().AddAvatarToRoom(visitorClient));

        Assert.Equal(0, _room.GetRoomUserManager().GetRoomUserByHabbo(visitorClient.GetHabbo().Id)!.VisibleEffect);
    }

    // Worn Wired effect, own effect, ints and whether the furni (effect 30) is picked, then the answers of both conditions.
    [Theory]
    [InlineData(5, 0, new[] { 5, 0 }, false, true)]
    [InlineData(5, 0, new[] { 6, 0 }, false, false)]
    [InlineData(0, 5, new[] { 5, 0 }, false, false)]
    [InlineData(0, 5, new[] { 0, 0 }, false, true)]
    [InlineData(5, 0, new[] { 0, 0 }, false, false)]
    [InlineData(30, 0, new[] { 0, 1 }, true, true)]
    [InlineData(5, 0, new[] { 5, 1 }, true, false)]
    [InlineData(0, 30, new[] { 0, 1 }, true, false)]
    public async Task TheConditionsReadTheWiredEffectOnly(int wired, int own, int[] ints, bool picked, bool has)
    {
        var (_, _, visitor, visitorClient, _) = CinematicRoom();
        FxFurni(FxWater, 30, 3, 2);
        uint[] picks = picked ? [FxWater] : [];
        await ConditionStack(0, "check", HasEffect, ints, picks, "HAS");
        await ConditionStack(1, "check", HasNoEffect, ints, picks, "NOT");
        visitor.ApplyEffect(own);
        visitor.SetWiredEffect(wired);
        ClearPackets(visitorClient);

        Say(visitor, "check");

        Assert.Equal([has ? "HAS" : "NOT"], CineMessages(visitorClient));
    }

    [Theory]
    [InlineData(0, 5, 5)]
    [InlineData(0, 235, 235)]
    [InlineData(0, 0, 0)]
    [InlineData(0, 25, 7)]
    [InlineData(0, 102, 7)]
    [InlineData(1, 1, 7)]
    [InlineData(2, 1, 7)]
    [InlineData(3, 2, 7)]
    public void ChangeVariableAssignsAnEffectOfTheListOnly(int operation, int value, int effect)
    {
        var (actor, _, service) = BuiltInRuntimeRoom();
        actor.SetWiredEffect(7);
        SaveRuntimeBox(service, Change, 1, "-247", value, false, operation);

        FireRuntimeStack(actor);

        Assert.Equal(effect, actor.WiredEffect);
    }

    [Fact]
    public void TheEffectVariablesShowTheWiredAndTheVisibleEffect()
    {
        var (_, _, visitor, _, _) = CinematicRoom();
        var builtins = new RoomWiredBuiltinVariables(_room);
        var holder = WiredVariableRuntimeFrames.UserHolder(visitor);
        var frame = new WiredVariableFrame(RoomId, [holder]);
        long? Read(string key) => builtins.Read(new(holder.Target, "internal:" + key), holder, frame)?.Value;

        Assert.Equal((0L, null), (Read("@wired_effect"), Read("@effect")));
        visitor.ApplyEffect(12);
        visitor.SetWiredEffect(5);
        Assert.Equal((5L, 5L), (Read("@wired_effect"), Read("@effect")));
        visitor.ApplyEffect(30);
        Assert.Equal((5L, 30L), (Read("@wired_effect"), Read("@effect")));
    }

    [Fact]
    public async Task ABedWithAnEffectGivesItOnTheTickAfterLyingDown()
    {
        var (actor, bed) = await InPlaceRoom(noAnimation: false, altitude: false, turn: false, moveToUser: false, west: true);
        var habbo = _client.GetHabbo();
        habbo.Client = _client;
        habbo.Effects = new Plus.HabboHotel.Users.Effects.EffectsComponent(TimeProvider.System);
        habbo.Effects.Init(habbo);
        bed.Definition.InteractionType = InteractionType.Bed;
        bed.Definition.Walkable = true;
        bed.Definition.EffectId = 114;
        bed.Definition.Height = 1.3;
        bed.Definition.Width = 1;
        Assert.True(WiredRoomOperations.MoveItem(_room, bed, 2, 1, height: 0, animate: false, announce: false));
        Assert.True(WiredRoomOperations.MoveItem(_room, bed, 2, 2, height: 0, animate: false, announce: false));
        await new MoveAvatarEvent(new RoomAvatarActionService(TimeProvider.System, null!, null!)).Parse(_client, ClientPacket(2, 2));

        while (!actor.HasStatus("lay")) {
            ExecutorTick();
        }

        Assert.Equal("1.3 114", actor.Statusses["lay"]);
        Assert.Empty(EffectsSent());
        ExecutorTick();
        Assert.Equal([(actor.VirtualId, 114)], EffectsSent());
        ExecutorTick();
        Assert.Empty(EffectsSent());

        await WalkTo(actor, 2, 1);
        Assert.False(actor.HasStatus("lay"));
        Assert.Equal(114, actor.CurrentEffect);
    }

    private (int User, int Effect)[] EffectsSent() => [.. _client.Packets.Where(packet => packet.Header == ServerPacketHeader.AvatarEffectComposer)
        .Select(packet => (BinaryPrimitives.ReadInt32BigEndian(packet.Body), BinaryPrimitives.ReadInt32BigEndian(packet.Body.AsSpan(4))))];
}
