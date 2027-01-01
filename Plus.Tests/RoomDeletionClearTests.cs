using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

public partial class PlacedFurniRoomTests
{
    [Fact]
    public void ClearingInventoryAfterTheFirstReturnDoesNotBringBackTheNextItem()
    {
        var (deletion, clear, store) = PrepareRoomDeletionWithTwoItems();
        var inventory = _client.GetHabbo().Inventory!.Furniture;
        var visibleBeforeClear = 0;
        var cleared = false;
        _client.BeforeCapture = header =>
        {
            if (header == ServerPacketHeader.FurniListUpdateComposer) {
                _client.BeforeCapture = null;
                visibleBeforeClear = inventory.GetItems.Count();
                cleared = clear.TryClear(_client, _room);
            }
        };

        deletion.Delete(_room);

        Assert.Equal(1, visibleBeforeClear);
        Assert.True(cleared);
        Assert.Equal([30u, 31u], store.Cleared.Order());
        Assert.Empty(inventory.GetItems);
        Assert.Empty(_room.GetRoomItemHandler().GetWallAndFloor);
        // The first return and the clear each send an update. The second removal sends none.
        Assert.Equal(2, _client.Sent.Count(header => header == ServerPacketHeader.FurniListUpdateComposer));
    }

    [Fact]
    public void AFailedClearAcknowledgementInvalidatesPendingRoomReturns()
    {
        var (deletion, clear, store) = PrepareRoomDeletionWithTwoItems();
        var inventory = _client.GetHabbo().Inventory!.Furniture;
        uint? pending = null;
        Exception? error = null;
        store.LoseAcknowledgement = true;
        _client.BeforeCapture = header =>
        {
            if (header == ServerPacketHeader.FurniListUpdateComposer) {
                _client.BeforeCapture = null;
                error = Record.Exception(() => clear.TryClear(_client, _room));
                pending = store.Cleared.Single(id => !inventory.HasItem(id));
            }
        };

        deletion.Delete(_room);

        Assert.IsType<IOException>(error);
        Assert.NotNull(pending);
        Assert.False(inventory.HasItem(pending.Value));
    }

    [Fact]
    public void ReturningTwoItemsToOneOwnerNeedsAtMostOneAvailabilityQuery()
    {
        var (deletion, _, store) = PrepareRoomDeletionWithTwoItems();

        deletion.Delete(_room);

        Assert.Equal([30u, 31u], _client.GetHabbo().Inventory!.Furniture.GetItems.Select(item => item.Id).Order());
        Assert.InRange(store.AvailabilityQueries, 0, 1);
    }

    private (RoomDeletionService Deletion, InventoryClearService Clear, ReturnedFurnitureStore Store) PrepareRoomDeletionWithTwoItems()
    {
        Viewer();
        _client.GetHabbo().Client = _client;
        Add(30, 1, 1);
        Add(31, 2, 1);
        _client.Sent.Clear();
        var clients = new SharedTestClients { Online = { [7] = _client } };
        var accounts = new AccountSessionGate(TimeSpan.Zero);
        var store = new ReturnedFurnitureStore(_room);
        var rooms = Proxy<IRoomManager>((_, _) => null);

        return (new(clients, rooms, store, accounts), new(store, accounts, clients), store);
    }

    private sealed class ReturnedFurnitureStore(Room room) : IRoomDeletionStore, IInventoryClearStore
    {
        private readonly Dictionary<uint, int> _inventory = [];
        public bool LoseAcknowledgement { get; set; }
        public int AvailabilityQueries { get; private set; }
        public uint[] Cleared { get; private set; } = [];

        public IReadOnlyDictionary<uint, int> Delete(uint roomId)
        {
            Assert.Equal(room.Id, roomId);

            foreach (var item in room.GetRoomItemHandler().GetWallAndFloor) {
                _inventory.Add(item.Id, item.UserId);
            }

            // Both rows are committed before the first notification. A clear must leave the commit snapshot intact.
            return new Dictionary<uint, int>(_inventory);
        }

        public IReadOnlySet<uint> AvailableReturnedIds(int ownerId, uint[] itemIds)
        {
            AvailabilityQueries++;

            return itemIds.Where(id => _inventory.GetValueOrDefault(id) == ownerId).ToHashSet();
        }

        public InventoryClearResult DeleteAll(Habbo habbo)
        {
            Cleared = _inventory.Where(row => row.Value == habbo.Id).Select(row => row.Key).ToArray();

            foreach (var id in Cleared) {
                _inventory.Remove(id);
            }

            if (LoseAcknowledgement) {
                throw new IOException();
            }

            return new(Cleared, [], habbo.Credits, 0, 0, 0);
        }

        public InventoryClearResult? Delete(Habbo habbo, IReadOnlyCollection<uint> itemIds) => throw new NotSupportedException();
        public InventoryItem? AvailableDisc(uint discId, uint ownerId) => throw new NotSupportedException();
    }
}
