using Plus.Communication.Packets.Outgoing;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [Fact]
    public void RoomDeletionReturnsEachItemBeforeAnnouncingTheNextRemoval()
    {
        Viewer();
        _client.GetHabbo().Client = _client;
        Add(30, 1, 1);
        Add(31, 2, 1);
        var inventory = _client.GetHabbo().Inventory!.Furniture;
        var countsAtNotification = new List<int>();
        _client.Sent.Clear();
        _client.BeforeCapture = header =>
        {
            if (header == ServerPacketHeader.FurniListUpdateComposer) {
                countsAtNotification.Add(inventory.GetItems.Count());
            }
        };

        DeletionService(() => { }, () => { }).Delete(_room);

        const uint remove = ServerPacketHeader.ObjectRemoveComposer;
        const uint update = ServerPacketHeader.FurniListUpdateComposer;
        Assert.Equal([remove, update, remove, update], _client.Sent.Where(header => header is remove or update));
        Assert.Equal([1, 2], countsAtNotification);
    }
}
