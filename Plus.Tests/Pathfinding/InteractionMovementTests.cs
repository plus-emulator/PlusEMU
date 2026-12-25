using Plus.Communication.Flash;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Interactor;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.PathFinding;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [Fact]
    public void TeleporterTriggerAndApproachEachCaptureOneUtcInstant()
    {
        var item = InteractionItem(10, 1, 1, InteractionType.Teleport);
        var actor = ExecutorActor(1, 0);
        var interactor = Assert.IsType<InteractorTeleport>(item.Interactor);

        _interactionClock.Calls = 0;
        interactor.OnTrigger(_client, item, 0, true);
        Assert.Equal(_interactionClock.Now, actor.LastInteractionAt);
        Assert.Equal(TimeSpan.Zero, actor.LastInteractionAt!.Value.Offset);
        Assert.Equal(1, _interactionClock.Calls);

        item.InteractingUser = 0;
        _interactionClock.Calls = 0;
        Assert.True(interactor.StartFromApproach(item, actor));
        Assert.Equal(_interactionClock.Now, actor.LastInteractionAt);
        Assert.Equal(1, _interactionClock.Calls);
    }

    [Fact]
    public void TeleporterInteractionWindowAcceptsTheExactDeadlineOnly()
    {
        var interactionAt = _interactionClock.Now;

        Assert.True(InteractorTeleport.IsInteractionCurrent(interactionAt, interactionAt.AddSeconds(2).AddTicks(-1)));
        Assert.True(InteractorTeleport.IsInteractionCurrent(interactionAt, interactionAt.AddSeconds(2)));
        Assert.False(InteractorTeleport.IsInteractionCurrent(interactionAt, interactionAt.AddSeconds(2).AddTicks(1)));
        Assert.True(InteractorTeleport.IsInteractionCurrent(DateTimeOffset.MaxValue, interactionAt));
        Assert.False(InteractorTeleport.IsInteractionCurrent(null, interactionAt));
    }

    [Fact]
    public void OneWayGateClearsInteractionOnlyAfterTheCapturedUtcInstant()
    {
        var gate = InteractionItem(10, 1, 1, InteractionType.OneWayGate);
        var actor = ExecutorActor(1, 0);
        gate.InteractingUser = 99;

        void Trigger(DateTimeOffset interactionAt, bool expectedInteracting)
        {
            actor.LastInteractionAt = interactionAt;
            actor.InteractingGate = true;
            actor.GateId = gate.Id;
            _interactionClock.Calls = 0;
            gate.Interactor.OnTrigger(_client, gate, 0, true);
            Assert.Equal(expectedInteracting, actor.InteractingGate);
            Assert.Equal(expectedInteracting ? gate.Id : 0u, actor.GateId);
            Assert.Equal(1, _interactionClock.Calls);
        }

        Trigger(_interactionClock.Now.AddTicks(1), true);
        Trigger(_interactionClock.Now, true);
        Trigger(_interactionClock.Now.AddTicks(-1), false);
    }

    [Theory]
    [InlineData(InteractionType.Teleport)]
    [InlineData(InteractionType.Hopper)]
    public void TimedInteractorEntryUsesScopedMovementWhileWalkingIsLocked(InteractionType kind)
    {
        var item = InteractionItem(10, 1, 1, kind);
        var actor = ExecutorActor(1, 0);
        var ownerUpdates = 0;
        _client.BeforeCapture = header =>
        {
            if (header == ServerPacketHeader.ObjectUpdateComposer) {
                Assert.True(RoomOwnerScope.IsOwner(_room));
                ownerUpdates++;
            }
        };
        item.Interactor.OnTrigger(_client, item, 0, true);
        Assert.Equal(7, item.InteractingUser);
        Assert.Equal(2, actor.TeleDelay);
        ExecutorTick();
        Assert.Equal((1, 0), (actor.X, actor.Y));
        Assert.False(actor.CanWalk);
        Assert.False(actor.AllowOverride);
        Assert.Equal(MoveOrigin.Interaction, actor.Movement.Origin);
        Assert.Equal(new InteractionAuthorization(1, 0, 1, 1), actor.Movement.Profile.Interaction);
        Assert.False(actor.Movement.Profile.LegacyOverride);
        Assert.Contains("/mv 1,1,0.0/", ExecutorUpdate(actor).Status);
        Assert.Equal("1", item.LegacyDataString);
        Assert.True(ownerUpdates > 0);
        ExecutorTick();
        Assert.Equal((1, 1), (actor.X, actor.Y));
        Assert.False(actor.CanWalk);
        Assert.False(actor.AllowOverride);
    }

    [Theory]
    [InlineData(InteractionType.Teleport)]
    [InlineData(InteractionType.Hopper)]
    public void TimedInteractorSecondaryUserExitsWithScopedMovement(InteractionType kind)
    {
        var item = InteractionItem(10, 1, 1, kind);
        var actor = ExecutorActor(1, 1);
        actor.CanWalk = false;
        item.InteractingUser2 = 7;
        ExecutorTick();
        Assert.Equal(0, item.InteractingUser2);
        Assert.True(actor.CanWalk);
        Assert.False(actor.AllowOverride);
        Assert.Equal(MoveOrigin.Interaction, actor.Movement.Origin);
        Assert.Equal(new InteractionAuthorization(1, 1, 1, 0), actor.Movement.Profile.Interaction);
        Assert.Contains("/mv 1,0,0.0/", ExecutorUpdate(actor).Status);
        Assert.Equal("1", item.LegacyDataString);
        ExecutorTick();
        Assert.Equal((1, 0), (actor.X, actor.Y));
        Assert.True(actor.CanWalk);
        Assert.False(actor.AllowOverride);
    }

    // The gate opens at the click and closes as the user leaves it, each with one OneWayDoorStatus. The walk through it has no pause.
    [Fact]
    public void OneWayGateOpensAtOnceAndLetsTheUserThroughWithoutAPause()
    {
        var gate = InteractionItem(10, 1, 1, InteractionType.OneWayGate);
        var actor = ExecutorActor(1, 0);
        _client.Packets.Clear();
        _client.Sent.Clear();
        gate.Interactor.OnTrigger(_client, gate, 0, true);
        Assert.Equal([(10, 1, actor.VirtualId)], DoorStatuses());
        Assert.True(actor.CanWalk);
        ExecutorTick();
        Assert.Equal(MoveOrigin.Interaction, actor.Movement.Origin);
        Assert.Contains("/mv 1,1,0.0/", ExecutorUpdate(actor).Status);
        ExecutorTick();
        Assert.Equal((1, 1), (actor.X, actor.Y));
        Assert.Contains("/mv 1,2,0.0/", ExecutorUpdate(actor).Status);
        Assert.Equal("1", gate.LegacyDataString);
        Assert.Equal(1, gate.UpdateCounter);
        Assert.False(gate.UpdateNeeded);
        ExecutorTick();
        Assert.Equal((1, 2), (actor.X, actor.Y));
        Assert.EndsWith("///", ExecutorUpdate(actor).Status);
        Assert.Equal([(10, 0, actor.VirtualId)], DoorStatuses());
        Assert.True(_client.Packets.FindIndex(packet => packet.Header == ServerPacketHeader.OneWayDoorStatusComposer)
            < _client.Packets.FindIndex(packet => packet.Header == ServerPacketHeader.UserUpdateComposer));
        Assert.DoesNotContain(_client.Packets, packet => packet.Header == ServerPacketHeader.ObjectUpdateComposer);
        Assert.True(actor.CanWalk);
        Assert.False(actor.AllowOverride);
        Assert.Equal("0", gate.LegacyDataString);
        Assert.Equal(0, gate.InteractingUser);
        Assert.False(actor.InteractingGate);
        Assert.Equal(0u, actor.GateId);
        ExecutorTick();
        Assert.False(ExecutorUpdate(actor).Status.EndsWith("///"));
    }

    [Fact]
    public void OneWayGateClosesAndFreesAUserWhoCannotEnter()
    {
        var gate = InteractionItem(10, 1, 1, InteractionType.OneWayGate);
        var actor = ExecutorActor(1, 0);
        gate.Interactor.OnTrigger(_client, gate, 0, true);
        actor.Frozen = true;
        ExecutorTick();
        ExecutorTick();
        Assert.Equal([(10, 0, actor.VirtualId)], DoorStatuses());
        Assert.Equal((1, 0), (actor.X, actor.Y));
        Assert.True(actor.CanWalk);
        Assert.Equal(0, gate.InteractingUser);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(1, 2)]
    [InlineData(0, 1)]
    public void OneWayGateIgnoresAUserWhoIsNotInFrontOfIt(int x, int y)
    {
        var gate = InteractionItem(10, 1, 1, InteractionType.OneWayGate);
        var actor = ExecutorActor(x, y);
        _client.Packets.Clear();

        gate.Interactor.OnTrigger(_client, gate, 0, true);
        ExecutorTick();

        Assert.Empty(DoorStatuses());
        Assert.Null(actor.Movement.Commands.Read());
        Assert.Equal((x, y), (actor.X, actor.Y));
    }

    // A walk to another tile replaces the walk through the gate, which closes at the request.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void OneWayGateClosesAtOnceWhenItsUserWalksElsewhere(int ticks)
    {
        var gate = InteractionItem(10, 1, 1, InteractionType.OneWayGate);
        var actor = ExecutorActor(1, 0);
        gate.Interactor.OnTrigger(_client, gate, 0, true);

        for (var tick = 0; tick < ticks; tick++) {
            ExecutorTick();
        }

        _client.Packets.Clear();
        MoveAction().Move(_client, 3, 0);
        Assert.Equal([(10, 0, actor.VirtualId)], DoorStatuses());
        Assert.False(actor.InteractingGate);
        Assert.Equal(0, gate.InteractingUser);
        _client.Packets.Clear();

        for (var tick = 0; tick < 8; tick++) {
            ExecutorTick();
        }

        Assert.Empty(DoorStatuses());
        Assert.Equal((3, 0), (actor.X, actor.Y));
        Assert.Equal("0", gate.LegacyDataString);
    }

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(1, 1, 1)]
    [InlineData(2, 1, 2)]
    public void ACameraWithoutWalkingClosesTheGateAndStopsItsUserAfterTheStep(int ticks, int x, int y)
    {
        var gate = InteractionItem(10, 1, 1, InteractionType.OneWayGate);
        var actor = ExecutorActor(1, 0);
        gate.Interactor.OnTrigger(_client, gate, 0, true);

        for (var tick = 0; tick < ticks; tick++) {
            ExecutorTick();
        }

        _client.Packets.Clear();
        _room.GetWired().ControlCamera(actor, new(800, false, true, false, true));
        Assert.Equal([(10, 0, actor.VirtualId)], DoorStatuses());
        _client.Packets.Clear();

        for (var tick = 0; tick < 4; tick++) {
            ExecutorTick();
        }

        Assert.Empty(DoorStatuses());
        Assert.Equal((x, y), (actor.X, actor.Y));
        Assert.Equal((4, 4), (actor.RotHead, actor.RotBody));
        Assert.False(actor.HasStatus("mv"));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 3)]
    public void ACameraWithoutWalkingStopsAWalkAfterTheStep(bool allowWalk, int x)
    {
        var actor = ExecutorActor(0, 0);
        MoveAction().Move(_client, 3, 0);
        ExecutorTick();
        Assert.Contains("/mv 1,0,0.0/", ExecutorUpdate(actor).Status);

        _room.GetWired().ControlCamera(actor, new(800, false, true, allowWalk, true));

        for (var tick = 0; tick < 5; tick++) {
            ExecutorTick();
        }

        Assert.Equal((x, 0), (actor.X, actor.Y));
        Assert.False(actor.HasStatus("mv"));
    }

    private static RoomAvatarActionService MoveAction() => new(TimeProvider.System, Proxy<Plus.HabboHotel.Quests.IQuestManager>((_, _) => null), TestRewardProgress.Unused);

    private (int Item, int State, int User)[] DoorStatuses() => [.. _client.Packets.Where(packet => packet.Header == ServerPacketHeader.OneWayDoorStatusComposer)
        .Select(packet => new FlashIncomingPacket { Buffer = packet.Body.ToArray() }).Select(body => (body.ReadInt(), body.ReadInt(), body.ReadInt()))];

    [Fact]
    public void PickedUpTeleporterRestartsItsDoorCycleWhenPlacedAgain()
    {
        var item = InteractionItem(10, 1, 1, InteractionType.Teleport);
        _room.GetRoomItemHandler().RemoveFurniture(_client, item.Id);
        ExecutorTick();
        Assert.Equal(0, item.UpdateCounter);

        item.RoomId = RoomId;
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, item, 1, 1, 0, true, false, false));
        var actor = ExecutorActor(1, 0);
        item.Interactor.OnTrigger(_client, item, 0, true);
        ExecutorTick();
        Assert.Equal("1", item.LegacyDataString);
        Assert.Contains("/mv 1,1,0.0/", ExecutorUpdate(actor).Status);
    }

    [Fact]
    public void TimedTeleporterTransfersToLinkedItemThenUsesItsFrontExit()
    {
        var database = LandingDatabase(11, RoomId);
        _databaseField.SetValue(null, database);
        Handler(new(), travel: new ItemTravelStore(database));
        var source = InteractionItem(10, 1, 1, InteractionType.Teleport);
        var target = InteractionItem(11, 2, 2, InteractionType.Teleport);
        var actor = ExecutorActor(1, 0);
        source.Interactor.OnTrigger(_client, source, 0, true);
        ExecutorTick();
        ExecutorTick();
        Assert.Equal((1, 1), (actor.X, actor.Y));
        Assert.False(actor.CanWalk);
        ExecutorTick();
        Assert.Equal((2, 2), (actor.X, actor.Y));
        Assert.Contains(actor, _room.GetGameMap().GetRoomUsers(new(2, 2)));
        Assert.DoesNotContain(actor, _room.GetGameMap().GetRoomUsers(new(1, 1)));
        Assert.Equal(0, source.InteractingUser);
        Assert.Equal(0, target.InteractingUser2);
        Assert.Equal(MoveOrigin.Interaction, actor.Movement.Origin);
        Assert.Equal(new InteractionAuthorization(2, 2, 2, 1), actor.Movement.Profile.Interaction);
        Assert.Contains("/mv 2,1,0.0/", ExecutorUpdate(actor).Status);
        Assert.True(actor.CanWalk);
        Assert.False(actor.AllowOverride);
        ExecutorTick();
        Assert.Equal((2, 1), (actor.X, actor.Y));
        Assert.False(actor.AllowOverride);
    }

    [Fact]
    public void SameRoomTeleporterKeepsDestinationOccupancyWhenItsExitIsOutsideTheRoom()
    {
        var database = LandingDatabase(11, RoomId);
        _databaseField.SetValue(null, database);
        Handler(new(), travel: new ItemTravelStore(database));
        var source = InteractionItem(10, 1, 1, InteractionType.Teleport);
        var target = InteractionItem(11, 3, 3, InteractionType.Teleport);
        target.Rotation = 4;
        Assert.False(_room.GetGameMap().ValidTile(target.SquareInFront.X, target.SquareInFront.Y));
        var actor = ExecutorActor(1, 0);
        source.Interactor.OnTrigger(_client, source, 0, true);

        ExecutorTick();
        ExecutorTick();
        ExecutorTick();

        Assert.Equal((3, 3), (actor.X, actor.Y));
        Assert.Contains(actor, _room.GetGameMap().GetRoomUsers(new(3, 3)));
        Assert.DoesNotContain(actor, _room.GetGameMap().GetRoomUsers(new(1, 1)));
        ExecutorTick();
        ExecutorTick();
        Assert.Equal((3, 3), (actor.X, actor.Y));
        Assert.False(actor.HasStatus("mv"));
        Assert.Contains(actor, _room.GetGameMap().GetRoomUsers(new(3, 3)));
    }

    [Theory]
    [InlineData(InteractionType.Teleport)]
    [InlineData(InteractionType.Hopper)]
    public void InteractorFarClickApproachesWithoutAutomaticallyStartingInteraction(InteractionType kind)
    {
        var item = InteractionItem(10, 1, 1, kind);
        var actor = ApproachActor(2, 0, autoInteract: false);
        item.Interactor.OnTrigger(_client, item, 0, true);
        ExecutorTick();
        Assert.Equal(MoveOrigin.User, actor.Movement.Origin);
        Assert.Null(actor.Movement.Profile.Interaction);
        Assert.Contains("/mv 1,0,0.0/", ExecutorUpdate(actor).Status);
        ExecutorTick();
        Assert.Equal(item.SquareInFront, actor.Coordinate);
        Assert.Equal(0, item.InteractingUser);
        Assert.True(actor.CanWalk);
        Assert.False(actor.AllowOverride);
        Assert.Equal("0", item.LegacyDataString);
    }

    [Theory]
    [InlineData(InteractionType.Teleport)]
    [InlineData(InteractionType.Hopper)]
    [InlineData(InteractionType.OneWayGate)]
    public void FrozenRejectsNewTimedInteractorMovementWithoutGrantingGlobalOverride(InteractionType kind)
    {
        var item = InteractionItem(10, 1, 1, kind);
        var actor = ExecutorActor(1, 0);
        actor.Frozen = true;
        item.Interactor.OnTrigger(_client, item, 0, true);
        ExecutorTick();
        ExecutorTick();
        Assert.Equal((1, 0), (actor.X, actor.Y));
        Assert.False(actor.HasStatus("mv"));
        Assert.False(actor.AllowOverride);
        Assert.Equal(MoveOrigin.Interaction, actor.Movement.Commands.Read()!.Origin);
        Assert.False(actor.Movement.HasIntent);
    }

    [Theory]
    [InlineData(InteractionType.Teleport)]
    [InlineData(InteractionType.Hopper)]
    public void FreezedAcceptsTimedInteractionAndResumesItsScopedEntry(InteractionType kind)
    {
        var item = InteractionItem(10, 1, 1, kind);
        var actor = ExecutorActor(1, 0);
        actor.Freezed = true;
        item.Interactor.OnTrigger(_client, item, 0, true);
        ExecutorTick();
        Assert.Equal(MoveOrigin.Interaction, actor.Movement.Origin);
        Assert.True(actor.Movement.HasIntent);
        Assert.False(actor.HasStatus("mv"));
        Assert.False(actor.AllowOverride);
        Assert.Equal((1, 0), (actor.X, actor.Y));
        actor.Freezed = false;
        ExecutorTick();
        Assert.Contains("/mv 1,1,0.0/", ExecutorUpdate(actor).Status);
        ExecutorTick();
        Assert.Equal((1, 1), (actor.X, actor.Y));
        Assert.False(actor.AllowOverride);
    }

    [Fact]
    public void TimedInteractorAuthorizationCannotEnterAnUnrelatedBlockedNeighbour()
    {
        var item = InteractionItem(10, 1, 1, InteractionType.Teleport);
        Add(12, 2, 0, height: 4, stackable: false);
        var actor = ExecutorActor(1, 0);
        item.Interactor.OnTrigger(_client, item, 0, true);
        ExecutorTick();
        var navigation = _room.GetGameMap().Navigation!;
        var result = new MovementRules(navigation.Grid, navigation.Settings).CanStep(actor.Movement.Profile,
            new(actor.X, actor.Y, actor.Z), navigation.Grid.Position(navigation.Grid.Tile(2, 0)),
            StepPurpose.Interaction, OccupancyView.Execution);
        Assert.False(actor.AllowOverride);
        Assert.False(actor.Movement.Profile.LegacyOverride);
        Assert.Equal(StepReason.InteractionDenied, result.Reason);
    }

    private Item InteractionItem(uint id, int x, int y, InteractionType kind)
    {
        var item = Add(id, x, y, type: kind);
        InitializeNativeState(item);

        return item;
    }
}
