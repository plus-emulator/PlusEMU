using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Inventory.Furniture;

namespace Plus.HabboHotel.Rooms;

public interface IRoomDeletionService
{
    /// <summary>Returns placed furniture to its owners, unloads the room and deletes it with its rights, visits and favourites.</summary>
    void Delete(Room room);
}

public sealed class RoomDeletionService(IGameClientManager clients, IRoomManager rooms, IRoomDeletionStore store,
    IAccountSessionGate accounts, ILogger<RoomDeletionService>? logger = null) : IRoomDeletionService
{
    public void Delete(Room room)
    {
        var roomId = room.Id;

        if (room.GetRoomItemHandler() is not { } handler || !handler.TryBeginDeletion()) {
            return;
        }

        Item[] items;
        IReadOnlyDictionary<uint, int> owners;

        try {
            items = handler.GetWallAndFloor.Where(item => item is { IsTemporary: false }).ToArray();
            owners = store.Delete(roomId);
        }
        catch {
            handler.CancelDeletion();
            throw;
        }

        try {
            var returns = owners.GroupBy(pair => pair.Value)
                .ToDictionary(group => group.Key, group => new ReturnedFurniture(group.Select(pair => pair.Key).ToArray()));

            foreach (var item in items) {
                try {
                    var ownerId = owners.GetValueOrDefault(item.Id);

                    if (Detach(handler, item, ownerId)) {
                        Publish(ownerId, item, returns[ownerId]);
                    }
                }
                catch (Exception error) {
                    logger?.LogError(error, "Could not return item {ItemId} after deleting room {RoomId}", item.Id, roomId);
                }
            }
        }
        finally {
            rooms.UnloadRoom(roomId);
        }
    }

    private bool Detach(RoomItemHandling handler, Item item, int ownerId)
    {
        if (Music.RoomMusicDefinition.IsPlayer(item.Definition)) {
            item.LegacyDataString = "0";
        }

        var client = ownerId > 0 && item.OwnerId == ownerId ? clients.GetClientByUserId(ownerId) : null;
        var owner = client?.GetHabbo();
        var inventory = owner?.Id == ownerId ? owner.Inventory : null;

        return handler.RemoveFurniture(inventory == null ? null! : client!, item, transfer: null)
            && ownerId > 0 && item.OwnerId == ownerId;
    }

    private void Publish(int ownerId, Item item, ReturnedFurniture batch)
    {
        GameClient? client;

        using (accounts.Enter(ownerId)) {
            client = clients.GetClientByUserId(ownerId);
            var owner = client?.GetHabbo();

            if (client == null || owner?.Id != ownerId || owner.Inventory == null) {
                return;
            }

            lock (owner.WalletSync) {
                if (owner.AccessClosed || !ReferenceEquals(client.GetHabbo(), owner)) {
                    return;
                }

                var inventory = owner.Inventory.Furniture;

                if (!batch.CanReturn(store, ownerId, inventory, item.Id) || !inventory.AddItem(item.ToInventoryItem())) {
                    return;
                }
            }
        }

        client.Send(new FurniListUpdateComposer());
    }

    private sealed class ReturnedFurniture(uint[] ids)
    {
        private FurnitureInventoryComponent? _inventory;
        private long _removalVersion;
        private IReadOnlySet<uint>? _available;

        public bool CanReturn(IRoomDeletionStore store, int ownerId, FurnitureInventoryComponent inventory, uint id)
        {
            // A clear or login between two notifications invalidates the batch.
            var version = inventory.RemovalVersion;

            if (_available == null || !ReferenceEquals(inventory, _inventory) || version != _removalVersion) {
                var pending = ids.Where(candidate => !inventory.HasItem(candidate)).ToArray();
                _available = pending.Length == 0 ? new HashSet<uint>() : store.AvailableReturnedIds(ownerId, pending);
                _inventory = inventory;
                _removalVersion = version;
            }

            return _available.Contains(id);
        }
    }
}
