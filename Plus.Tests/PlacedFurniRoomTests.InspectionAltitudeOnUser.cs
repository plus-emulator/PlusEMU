using Plus.Communication.Packets.Outgoing;
using Xunit;

namespace Plus.Tests;

// The inspection tab changes the altitude of a furni with the users on it, in one animated WiredMovements, just like a wired action.
public partial class PlacedFurniRoomTests
{
    [Theory]
    [InlineData(0.0, 30, 0.0, 0.3, 0.5, 0.8)]
    [InlineData(0.3, 0, 0.3, 0.0, 0.8, 0.5)]
    public async Task AnInspectionAltitudeWriteMovesTheUserOnTheFurniWithIt(double startZ, int value,
        double furniFrom, double furniTo, double userFrom, double userTo)
    {
        var (actor, tile, _) = BuiltInRuntimeRoom();
        await UserOnTop(actor, tile, startZ);
        InspectionInstallModule();
        _client.Packets.Clear();

        await InspectionWrite(tile.Id, "@altitude", value);

        var packet = Assert.Single(WiredMovementPackets(_client.Packets));
        WiredEntry[] expected = [new(1, (int)tile.Id, furniFrom, furniTo, 500), new(0, actor.VirtualId, userFrom, userTo, 500)];
        Assert.Equal(expected, packet);
        Assert.DoesNotContain(_client.Packets, sent => sent.Header == ServerPacketHeader.ObjectUpdateComposer);
        AssertBoundTo(actor, tile, userTo);
    }
}
