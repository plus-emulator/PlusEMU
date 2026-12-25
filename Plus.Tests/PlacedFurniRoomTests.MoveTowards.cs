using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Flash;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Rooms;
using Xunit;

namespace Plus.Tests;

// Move Furni Towards in a room: one slide straight to the last tile, in the packet of the firing.
public partial class PlacedFurniRoomTests
{
    private const uint Walker = 1180, Walker2 = 1181;

    [Theory]
    [InlineData(1, 2, 2)]
    [InlineData(2, 1, 3)]
    [InlineData(100, 1, 3)]
    public async Task AFurniSlidesOnceToTheLastTileOfItsWalkToTheUser(int tiles, int x, int y)
    {
        var (visitor, walker) = await TowardsRoom([1, tiles], [Walker]);

        Say(visitor, "go");

        Assert.Equal([(Walker, 3, 1, x, y)], Slides());
        Assert.Equal((x, y), (walker.GetX, walker.GetY));
        Assert.DoesNotContain(_client.Packets, packet => packet.Header == ServerPacketHeader.ObjectUpdateComposer);
    }

    [Fact]
    public async Task TheHeightMapFollowsAWiredMoveOnTheNextRoomTickAsOneUpdate()
    {
        var (visitor, _) = await TowardsRoom([1, 1], [Walker]);
        ExecutorTick();
        _client.Packets.Clear();

        Say(visitor, "go");

        Assert.Single(_client.Packets, packet => packet.Header == ServerPacketHeader.WiredMovementsComposer);
        Assert.DoesNotContain(_client.Packets, packet => packet.Header == ServerPacketHeader.HeightMapUpdateComposer);

        ExecutorTick();

        Assert.Single(_client.Packets, packet => packet.Header == ServerPacketHeader.HeightMapUpdateComposer);
    }

    [Fact]
    public async Task AFurniNextToTheUserStays()
    {
        var (visitor, _) = await TowardsRoom([1, 100], [Walker]);
        Say(visitor, "go");
        _client.Packets.Clear();

        Say(visitor, "go");

        Assert.Empty(Slides());
    }

    [Fact]
    public async Task AFurniWalksOntoTheTargetFurni()
    {
        var (visitor, walker) = await TowardsRoom([0, 100], [Walker], [CineFurni2]);

        Say(visitor, "go");

        Assert.Equal([(Walker, 3, 1, 0, 2)], Slides());
        Assert.Equal(0.5, walker.GetZ, 3);
    }

    [Fact]
    public async Task TheMoversOfOneRunShareOnePacketAndDoNotShareATile()
    {
        var second = Furni(Walker2, InteractionType.None, WiredBoxType.None);
        var (visitor, _) = await TowardsRoom([1, 1], [Walker, Walker2], prepare: () =>
            Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, second, 3, 2, 0, true, false, false)));

        Say(visitor, "go");

        Assert.Single(_client.Packets, packet => packet.Header == ServerPacketHeader.WiredMovementsComposer);
        Assert.Equal([Walker, Walker2], Slides().Select(slide => slide.Id).Order());
    }

    [Fact]
    public async Task ARiderStaysBehindWhenTheFurniWalksAway()
    {
        var (visitor, _) = await TowardsRoom([1, 1], [Walker]);
        var rider = _room.GetRoomUserManager().GetRoomUsers().Single(user => user != visitor);
        Stand(rider, 3, 1);

        Say(visitor, "go");

        Assert.Equal([(Walker, 3, 1, 2, 2)], Slides());
        Assert.Equal((3, 1), (rider.X, rider.Y));
    }

    [Fact]
    public async Task WithoutAnimationTheWalkIsAnObjectUpdate()
    {
        var (visitor, walker) = await TowardsRoom([1, 2], [Walker]);
        AddFollowBox(CineBox + 40, "wf_xtra_mov_no_animation", new());
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, _room.GetRoomItemHandler().GetItem(CineBox + 40), 0, 0, 0, false, false, false));
        _client.Packets.Clear();

        Say(visitor, "go");

        Assert.Empty(Slides());
        Assert.Single(_client.Packets, packet => packet.Header == ServerPacketHeader.ObjectUpdateComposer);
        Assert.Equal((1, 3), (walker.GetX, walker.GetY));
    }

    [Fact]
    public async Task FurniStayWhenTheRoomHasUsedUpItsWorkForNow()
    {
        var (visitor, walker) = await TowardsRoom([1, 1], [Walker]);
        _room.GetWired().MoveTowardsWork.Spend(int.MaxValue);

        Say(visitor, "go");

        Assert.Empty(Slides());
        Assert.Equal((3, 1), (walker.GetX, walker.GetY));
    }

    // A room tick can come a little early, so the work comes back bit by bit.
    [Fact]
    public void TheWorkOfARoomComesBackInHalfASecond()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var work = new WiredWorkBudget(clock, 100);

        for (var tick = 0; tick < 5; tick++) {
            Assert.False(work.IsSpent);
            work.Spend(99);
            Assert.False(work.IsSpent);
            work.Spend(1);
            Assert.True(work.IsSpent);
            clock.Advance(TimeSpan.FromMilliseconds(499));
        }
    }

    [Fact]
    public async Task FurniThatHadToWaitGoFirstTheNextTime()
    {
        var second = Furni(Walker2, InteractionType.None, WiredBoxType.None);
        var (visitor, _) = await TowardsRoom([1, 1], [Walker, Walker2], prepare: () =>
            Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, second, 3, 2, 0, true, false, false)));
        var work = _room.GetWired().MoveTowardsWork;
        work.Skip(1);
        work.Spend(int.MaxValue);

        Say(visitor, "go");

        Assert.Empty(Slides());
        Assert.Equal(1, work.TakeSkipped());
        Assert.Equal(0, work.TakeSkipped());
    }

    private async Task<(RoomUser Visitor, Item Walker)> TowardsRoom(int[] ints, uint[] movers, uint[]? targets = null, Action? prepare = null)
    {
        var (_, owner, visitor, _, _) = CinematicRoom();
        Stand(visitor, 0, 3);
        Stand(owner, 3, 3);
        var walker = Furni(Walker, InteractionType.None, WiredBoxType.None);
        walker.Definition.Walkable = true;
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, walker, 3, 1, 0, true, false, false));
        prepare?.Invoke();
        AddSpeechBox(CineSay, "wf_trg_says_something", new() { IntParams = [1, 0, 0], Text = "go" }, 0, 0, 0);
        PlaceSavedBox(CineBox, MoveTowards, 0, 0, 1);
        Assert.Equal("saved", await SaveRaw(CineBox, MoveTowards, ints, movers, [100, targets == null ? 0 : 101], [0], 0, targets));
        _client.Packets.Clear();

        return (visitor, walker);
    }

    private (uint Id, int FromX, int FromY, int X, int Y)[] Slides() => [.. _client.Packets
        .Where(packet => packet.Header == ServerPacketHeader.WiredMovementsComposer)
        .SelectMany(packet =>
        {
            var body = new FlashIncomingPacket { Buffer = packet.Body };
            var slides = new List<(uint, int, int, int, int)>();

            for (var count = body.ReadInt(); count > 0; count--) {
                Assert.Equal(1, body.ReadInt());
                var (fromX, fromY, x, y) = (body.ReadInt(), body.ReadInt(), body.ReadInt(), body.ReadInt());
                body.ReadString();
                body.ReadString();
                slides.Add(((uint)body.ReadInt(), fromX, fromY, x, y));
                Assert.Equal(500, body.ReadInt());
                body.ReadInt();
                Assert.False(body.ReadBool());
                Assert.False(body.ReadBool());
            }

            return slides;
        })];
}
