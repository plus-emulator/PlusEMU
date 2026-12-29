using System.Drawing;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Interactor;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Rooms;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [Theory]
    [InlineData(0.0, false)]
    [InlineData(0.0, true)]
    [InlineData(0.3, false)]
    [InlineData(0.3, true)]
    [InlineData(2.0, false)]
    public void AGateOnTopOfOtherFurniOpensAndCloses(double height, bool wired)
    {
        var gate = GateOnFurni(height);
        ActorOn(new Point(0, 2));

        Assert.Equal(height, gate.GetZ);

        foreach (var state in new[] { "1", "0", "1", "0" }) {
            if (wired) {
                new InteractorGate().OnWiredTrigger(gate);
            }
            else {
                new InteractorGate().OnTrigger(_client, gate, 0, true);
            }

            ExecutorTick();
            Assert.Equal(state, gate.LegacyDataString);
        }
    }

    [Fact]
    public void AGateOnTopOfOtherFurniStaysOpenWhileAUserStandsInIt()
    {
        var gate = GateOnFurni(0.3, "1");
        ActorOn(gate.Coordinate);

        new InteractorGate().OnTrigger(_client, gate, 0, true);
        ExecutorTick();

        Assert.Equal("1", gate.LegacyDataString);
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("1", 1)]
    public void OnlyAnOpenGateOnTopOfOtherFurniLetsUsersThrough(string state, byte walkState)
    {
        var gate = GateOnFurni(0.3, state);

        Assert.Equal(walkState, _room.GetGameMap().ItemWalkState(gate));
        Assert.Equal(walkState, _room.GetGameMap().GetFloorStatus(gate.Coordinate));
    }

    private Item GateOnFurni(double height, string state = "0")
    {
        var tile = Furni(19, InteractionType.None, WiredBoxType.None);
        tile.Definition.Height = height;
        tile.Definition.Walkable = tile.Definition.Stackable = true;
        tile.Definition.Width = tile.Definition.Length = 1;
        Assert.True(_room.GetRoomItemHandler().SetFloorItem(null!, tile, 1, 1, 0, true, false, false));

        return ClosableGate(state: state);
    }
}
