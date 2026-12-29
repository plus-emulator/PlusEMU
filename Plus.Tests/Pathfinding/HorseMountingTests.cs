using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.PathFinding;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    private const string RidingRoom = "0000000\r0000000\r0000000\r0000000\r0000000\r0000000\r0000000";

    [Theory]
    [InlineData(0, 2, 3)]
    [InlineData(1, 2, 2)]
    [InlineData(2, 3, 2)]
    [InlineData(3, 4, 2)]
    [InlineData(4, 4, 3)]
    [InlineData(5, 4, 4)]
    [InlineData(6, 3, 4)]
    [InlineData(7, 2, 4)]
    public void ARiderGetsOffOnTheLeftAndFacesTheHorse(int rotation, int x, int y)
    {
        var (rider, horse) = MountedAt(3, 3, rotation);

        RideExternalHorse(horse, mount: false);
        ExecutorTick();

        Assert.False(rider.RidingHorse);
        Assert.Equal(0d, rider.Z);
        Assert.Equal((x, y), (rider.SetX, rider.SetY));
        Assert.True(rider.HasStatus("mv"));

        ExecutorTick();
        Assert.Equal((x, y), (rider.X, rider.Y));
        Assert.Equal(Rotation.Calculate(x, y, 3, 3), rider.RotBody);
        Assert.Equal(rider.RotBody, rider.RotHead);
        Assert.Equal((3, 3), (horse.X, horse.Y));
        Assert.Equal(rotation, horse.RotBody);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void ARiderTakesTheNextFreeSideWhenTheOnesBeforeAreBlocked(int blocked)
    {
        (int X, int Y)[] sides = [(2, 3), (4, 3), (2, 4), (4, 4), (3, 4), (3, 2)];
        var (rider, horse) = MountedAt(3, 3, 0, sides[..blocked]);

        RideExternalHorse(horse, mount: false);
        ExecutorTick();
        ExecutorTick();

        Assert.Equal(sides[blocked], (rider.X, rider.Y));
    }

    [Fact]
    public void ADismountDuringAStepFinishesTheStepFirst()
    {
        var (rider, horse) = MountedAt(3, 5, 0);
        rider.MoveTo(3, 1);
        ExecutorTick();
        Assert.Equal((3, 4), (rider.SetX, rider.SetY));

        RideExternalHorse(horse, mount: false);
        ExecutorTick();

        Assert.False(rider.RidingHorse);
        Assert.Equal((3, 4), (rider.X, rider.Y));
        Assert.Equal((3, 4), (horse.X, horse.Y));

        ExecutorTick();
        ExecutorTick();
        Assert.Equal((2, 4), (rider.X, rider.Y));
        Assert.Equal(2, rider.RotBody);
        Assert.Equal((3, 4), (horse.X, horse.Y));
    }

    [Fact]
    public void ADismountShowsTheHorseWithoutARiderAtOnce()
    {
        var (_, horse) = MountedAt(3, 3, 0);
        _client.Packets.Clear();

        RideExternalHorse(horse, mount: false);

        Assert.False(HorseFigureRiding());
    }

    [Fact]
    public void ARiderFromADistanceMountsInFrontOfTheHorseThatTurnsToThem()
    {
        FallbackModel(RidingRoom);
        var rider = FallbackActor(3, 6);
        var horse = ExternalLifecycleHorse(3, 1);
        ExecutorTick();
        horse.RotBody = horse.RotHead = 0;

        RideExternalHorse(horse, mount: true);
        ExecutorTick();

        Assert.Equal((4, 4), (horse.RotBody, horse.RotHead));
        Assert.Equal((true, true), HorseMenuState());

        var trail = WalkUntilMounted(rider);

        Assert.Equal((3, 2), trail[^1]);
        Assert.Equal((3, 1, 1d), (rider.X, rider.Y, rider.Z));
        Assert.Equal((4, 4), (rider.RotBody, rider.RotHead));
    }

    [Fact]
    public void ARiderWalksOntoTheHorseWhenItsFrontIsBlocked()
    {
        FallbackModel(RidingRoom);
        BlockRidingTile(30, 3, 2);
        var rider = FallbackActor(3, 6);
        var horse = ExternalLifecycleHorse(3, 1);
        ExecutorTick();

        RideExternalHorse(horse, mount: true);
        var trail = WalkUntilMounted(rider);

        Assert.True(rider.RidingHorse);
        Assert.DoesNotContain((3, 2), trail);
        Assert.Equal((3, 1, 1d), (rider.X, rider.Y, rider.Z));
        Assert.Equal((3, 1), (horse.X, horse.Y));
    }

    [Fact]
    public void AWalkClickDoesNotStopARiderOnTheWayToTheHorse()
    {
        FallbackModel(RidingRoom);
        var rider = FallbackActor(3, 6);
        var horse = ExternalLifecycleHorse(3, 1);
        ExecutorTick();
        RideExternalHorse(horse, mount: true);
        ExecutorTick();

        new RoomAvatarActionService(TimeProvider.System, Proxy<IQuestManager>((_, _) => null), Proxy<IRewardTrackManager>((_, _) => null)).Move(_client, 6, 6);
        WalkUntilMounted(rider);

        Assert.True(rider.RidingHorse);
        Assert.Equal((3, 1), (rider.X, rider.Y));
    }

    [Fact]
    public void ADismountOnTheWayToTheHorseStopsTheWalk()
    {
        FallbackModel(RidingRoom);
        var rider = FallbackActor(3, 6);
        var horse = ExternalLifecycleHorse(3, 1);
        ExecutorTick();
        RideExternalHorse(horse, mount: true);
        ExecutorTick();
        _client.Packets.Clear();

        RideExternalHorse(horse, mount: false);
        Assert.False(HorseFigureRiding());

        for (var tick = 0; tick < 8; tick++) {
            ExecutorTick();
        }

        Assert.False(rider.RidingHorse);
        Assert.Equal((3, 5), (rider.X, rider.Y));
        Assert.Equal((true, false), HorseMenuState());

        rider.MoveTo(6, 6);
        ExecutorTick();
        Assert.True(rider.HasStatus("mv"));
    }

    [Fact]
    public void AHorseIsFreeAgainWhenTheUserOnTheWayToItLeaves()
    {
        FallbackModel(RidingRoom);
        FallbackActor(3, 6);
        var horse = ExternalLifecycleHorse(3, 1);
        ExecutorTick();
        RideExternalHorse(horse, mount: true);
        ExecutorTick();
        Assert.True(PetAppearanceSnapshots.Horse(horse).Riding);

        _room.GetRoomUserManager().RemoveUserFromRoom(_client, true, false);
        ExecutorTick();

        Assert.False(PetAppearanceSnapshots.Horse(horse).Riding);
    }

    [Fact]
    public void AMountSendsTheHorseFigureAndNoSlide()
    {
        FallbackModel(RidingRoom);
        var rider = FallbackActor(2, 3);
        var horse = ExternalLifecycleHorse(3, 3);
        ExecutorTick();

        RideExternalHorse(horse, mount: true);
        ExecutorTick();

        Assert.True(rider.RidingHorse);
        Assert.True(HorseFigureRiding());
        Assert.DoesNotContain(ServerPacketHeader.SlideObjectBundleComposer, _client.Sent);
    }

    [Fact]
    public void PickingUpARiddenHorseLeavesTheRiderOnTheTile()
    {
        var (rider, horse) = MountedAt(3, 3, 0);
        _client.Packets.Clear();

        _room.GetGameMap().Navigation.Mounts.DetachPickedUpHorse(horse);
        Assert.False(HorseFigureRiding());
        _room.GetRoomUserManager().RemoveBot(horse.VirtualId, false);

        for (var tick = 0; tick < 3; tick++) {
            ExecutorTick();
        }

        Assert.False(rider.RidingHorse);
        Assert.Equal((3, 3, 0d), (rider.X, rider.Y, rider.Z));
        Assert.False(rider.HasStatus("mv"));
    }

    [Theory]
    [InlineData(0, 4, 2, 0, 1)]
    [InlineData(0, 4, 3, 2, 2)]
    [InlineData(1, 5, 3, 1, 2)]
    [InlineData(7, 4, 2, 1, 1)]
    public void ARidersHeadStaysOneStepBehindASmallTurn(int head, int x, int y, int expectedHead, int expectedBody)
    {
        var (rider, horse) = MountedAt(3, 3, head);
        rider.MoveTo(x, y);
        ExecutorTick();

        Assert.Equal((expectedHead, expectedBody), (rider.RotHead, rider.RotBody));
        Assert.Equal((expectedBody, expectedBody), (horse.RotHead, horse.RotBody));
    }

    [Fact]
    public void AnArrivingUserGetsTheDirectionAndThePostureOfTheHorse()
    {
        FallbackModel(RidingRoom);
        FallbackActor(1, 1);
        var horse = ExternalLifecycleHorse(3, 3);
        horse.RotBody = 6;

        Assert.Equal((6, "std"), (HorseUsersEntry(horse).Rotation, HorseUsersEntry(horse).Posture));

        horse.SetStatus("lay", "0.0");
        Assert.Equal("lay", HorseUsersEntry(horse).Posture);
    }

    private static (int Rotation, string Posture) HorseUsersEntry(RoomUser horse)
    {
        horse.BotData!.Name ??= "horse";
        horse.BotData.Motto ??= "";
        var packet = new HabbiconTestSupport.RecordingPacket();
        new UsersComposer(Assert.IsType<RoomUserSnapshot>(new TestRoomUserSnapshots().Capture(horse))).Compose(packet);

        return ((int)packet.Writes[9], (string)packet.Writes[^1]);
    }

    private (RoomUser Rider, RoomUser Horse) MountedAt(int x, int y, int rotation, params (int X, int Y)[] blocked)
    {
        FallbackModel(RidingRoom);

        for (var i = 0; i < blocked.Length; i++) {
            BlockRidingTile((uint)(30 + i), blocked[i].X, blocked[i].Y);
        }

        var (rider, horse) = JumpingRider((x, y), false);
        rider.RotBody = rider.RotHead = horse.RotBody = horse.RotHead = rotation;

        return (rider, horse);
    }

    private void BlockRidingTile(uint id, int x, int y)
    {
        var item = Furni(id, InteractionType.None, WiredBoxType.None);
        item.Definition.Walkable = false;
        item.Definition.Height = 1;
        item.Definition.Width = item.Definition.Length = 1;
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, item, x, y, 0, true, false, false));
    }

    private List<(int X, int Y)> WalkUntilMounted(RoomUser rider)
    {
        var trail = new List<(int X, int Y)>();

        for (var tick = 0; tick < 14 && !rider.RidingHorse; tick++) {
            if (rider.SetStep) {
                trail.Add((rider.SetX, rider.SetY));
            }

            ExecutorTick();
        }

        Assert.True(rider.RidingHorse);

        return trail;
    }

    private bool HorseFigureRiding()
    {
        var sent = _client.Packets.Last(packet => packet.Header == ServerPacketHeader.PetHorseFigureInformationComposer);

        return sent.Body[^1] == 1;
    }
}
