using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Users.Authentication;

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
            var returns = new Dictionary<int, List<Item>>();

            foreach (var item in items) {
                try {
                    var ownerId = owners.GetValueOrDefault(item.Id);

                    if (Detach(handler, item, ownerId)) {
                        if (!returns.TryGetValue(ownerId, out var batch)) {
                            returns.Add(ownerId, batch = []);
                        }

                        batch.Add(item);
                    }
                }
                catch (Exception error) {
                    logger?.LogError(error, "Could not return item {ItemId} after deleting room {RoomId}", item.Id, roomId);
                }
            }

            foreach (var (ownerId, batch) in returns) {
                try {
                    Publish(ownerId, batch);
                }
                catch (Exception error) {
                    logger?.LogError(error, "Could not update inventory for owner {OwnerId} after deleting room {RoomId}", ownerId, roomId);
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

    private void Publish(int ownerId, List<Item> batch)
    {
        GameClient? client;
        var added = 0;

        using (accounts.Enter(ownerId)) {
            client = clients.GetClientByUserId(ownerId);
            var owner = client?.GetHabbo();

            if (client == null || owner?.Id != ownerId || owner.Inventory == null) {
                return;
            }

            // A clear or a login can finish between the room commit and the account gate.
            var available = store.AvailableReturnedIds(ownerId, batch.Select(item => item.Id).ToArray());

            lock (owner.WalletSync) {
                if (owner.AccessClosed || !ReferenceEquals(client.GetHabbo(), owner)) {
                    return;
                }

                foreach (var item in batch) {
                    if (available.Contains(item.Id) && owner.Inventory.Furniture.AddItem(item.ToInventoryItem())) {
                        added++;
                    }
                }
            }
        }

        for (var i = 0; i < added; i++) {
            try {
                client.Send(new FurniListUpdateComposer());
            }
            catch (Exception error) {
                logger?.LogError(error, "Could not notify owner {OwnerId} of returned furniture", ownerId);
            }
        }
    }
}
