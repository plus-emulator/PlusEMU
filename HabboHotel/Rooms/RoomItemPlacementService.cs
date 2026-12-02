using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Communication.Packets.Outgoing.Rooms.Notifications;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.Core.Settings;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Users.Inventory;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Plugins;

namespace Plus.HabboHotel.Rooms;

public interface IRoomItemPlacementService
{
    void Place(Room room, GameClient session, string rawData);
    void Move(Room room, GameClient session, uint itemId, int x, int y, int rotation);
    void MoveWall(Room room, GameClient session, uint itemId, string location);
    void PlaceSticky(Room room, GameClient session, uint itemId, string location);

    /// <summary>
    /// Places a floor furni with this definition from the inventory of the player, for a plugin, with the rules of a player.
    /// Plugins are not asked or told, and the player gets no notice and no progress.
    /// </summary>
    /// <param name="state">A number state that the furni has, or empty to keep the state of the furni in the inventory.</param>
    /// <param name="height">The height in the room, or null for normal stacking.</param>
    FurniRefusal PlaceForPlugin(Room room, GameClient session, uint definitionId, int x, int y, int rotation, string state, double? height) => FurniRefusal.Ignored;

    /// <summary>Moves a floor furni for a plugin, with the rules of the player. Plugins are not asked or told.</summary>
    FurniRefusal MoveForPlugin(Room room, GameClient session, uint itemId, int x, int y, int rotation) => FurniRefusal.Ignored;
}

/// <summary>Why the hotel did not place or move a furni. A player gets a notice for some of these, and a plugin gets a reason.</summary>
public enum FurniRefusal
{
    None,

    /// <summary>The request did not fit, or the item is busy. A player gets no notice.</summary>
    Ignored,
    NoRights,
    RoomFull,
    NotInInventory,
    ExchangeElsewhere,
    OneMoodlight,
    OneToner,
    TypeLimit,
    OneHopper,

    /// <summary>The tile, the rotation or the height does not allow the furni.</summary>
    NotHere,
    WallFurni,
    State,
    NotInRoom,
}

public sealed class RoomItemPlacementService(ISettingsManager settings, IAchievementManager achievements,
    IRewardTrackManager rewardTracks, IQuestManager quests, ILogger<RoomItemPlacementService> logger) : IRoomItemPlacementService
{
    public void Place(Room room, GameClient session, string rawData)
    {
        // The client joins the fields with single spaces; a trailing separator (":w=1,1 l=0,0 l ") must not turn into an extra empty field that fails the wall position check.
        var data = rawData.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (data.Length == 0 || !uint.TryParse(data[0], out var itemId)) {
            return;
        }

        var hasRights = room.CheckRights(session, false, true);

        if (!hasRights) {
            session.Send(new RoomNotificationComposer("furni_placement_error", "message", "${room.error.cant_set_not_owner}"));

            return;
        }

        if (room.GetRoomItemHandler().GetWallAndFloor.Count() > Convert.ToInt32(settings.TryGetValue("room.item.placement_limit"))) {
            session.SendNotification($"You cannot have more than {Convert.ToInt32(settings.TryGetValue("room.item.placement_limit"))} items in a room!");

            return;
        }

        // Placed furniture comes out of the loaded inventory, so nothing is placed without one.
        var inventory = session.GetHabbo().Inventory;
        var inventoryItem = inventory?.Furniture.GetItem(itemId);

        if (inventory == null || inventoryItem == null) {
            return;
        }

        if (!inventoryItem.TryReserve()) {
            return;
        }

        try {
            var habbo = session.GetHabbo();

            if (habbo.WalletClosed || !ReferenceEquals(inventory.Furniture.GetItem(itemId), inventoryItem)) {
                return;
            }

            PlaceReserved(room, session, data, inventory, inventoryItem);
        }
        finally {
            inventoryItem.ReleaseReservation();
        }
    }

    private void PlaceReserved(Room room, GameClient session, string[] data, InventoryComponent inventory, InventoryItem inventoryItem)
    {
        if (!Music.RoomMusicDefinition.IsPlayer(inventoryItem.Definition)) {
            PlaceReservedCore(room, session, data, inventory, inventoryItem);

            return;
        }

        if (!room.Music.TryBeginPlacement()) {
            return;
        }

        try {
            PlaceReservedCore(room, session, data, inventory, inventoryItem);
        }
        finally {
            room.Music.EndPlacement();
        }
    }

    private void PlaceReservedCore(Room room, GameClient session, string[] data, InventoryComponent inventory, InventoryItem inventoryItem)
    {
        var itemId = inventoryItem.Id;
        var item = inventoryItem.ToRoomObject(session.GetHabbo());

        if (item.Definition.InteractionType == InteractionType.Exchange && room.OwnerId != session.GetHabbo().Id && !session.GetHabbo().Access.Can(PermissionKeys.RoomItemPlaceExchangeAnywhere)) {
            session.SendNotification("You cannot place exchange items in other people's rooms!");

            return;
        }

        //TODO: Make neat.
        switch (item.Definition.InteractionType) {
            case InteractionType.Moodlight: {
                    var moodData = room.MoodlightData;

                    if (moodData != null && room.GetRoomItemHandler().GetItem(moodData.ItemId) != null) {
                        session.SendNotification("You can only have one background moodlight per room!");

                        return;
                    }

                    break;
                }
            case InteractionType.Toner: {
                    var tonerData = room.TonerData;

                    if (tonerData != null && room.GetRoomItemHandler().GetItem(tonerData.ItemId) != null) {
                        session.SendNotification("You can only have one background toner per room!");

                        return;
                    }

                    break;
                }
            case var type when ConfigurationItemStates.IsLimitedToOne(type): {
                    if (ConfigurationItemStates.TypeLimitReached(room, item.Definition)) {
                        ConfigurationItemStates.SendTypeLimit(session);

                        return;
                    }

                    break;
                }
            case InteractionType.Hopper: {
                    if (room.GetRoomItemHandler().HopperCount > 0) {
                        session.SendNotification("You can only have one hopper per room!");

                        return;
                    }

                    break;
                }
            case InteractionType.Tent:
            case InteractionType.TentSmall: {
                    room.AddTent(item.Id);
                    break;
                }
        }

        if (!item.IsWallItem) {
            if (data.Length < 4) {
                return;
            }

            if (!int.TryParse(data[1], out var x)) {
                return;
            }

            if (!int.TryParse(data[2], out var y)) {
                return;
            }

            if (!int.TryParse(data[3], out var rotation)) {
                return;
            }

            var height = BuildHeight(room, session, item, x, y, rotation);

            if (!MayPlaceFloor(room, session, item, x, y, rotation, height)) {
                session.Send(new RoomNotificationComposer("furni_placement_error", "message", "${room.error.cant_set_item}"));

                return;
            }

            if (room.GetRoomItemHandler().SetFloorItem(session, item, x, y, rotation, true, false, true, height: height)) {
                inventory.Furniture.RemoveItem(itemId);
                session.Send(new FurniListRemoveComposer(itemId));

                if (session.GetHabbo().Id == room.OwnerId) {
                    achievements.ProgressAchievement(session, "ACH_RoomDecoFurniCount", 1);
                }

                rewardTracks.Progress(session, RewardTrackActions.PlaceItem);

                if (item.IsWired) {
                    try {
                        room.GetWired().LoadWiredBox(item);
                    }
                    catch (Exception exception) {
                        logger.LogError(exception, "Failed to load placed Wired item {ItemId} in room {RoomId}", item.Id, room.Id);
                    }
                }
            }
            else {
                session.Send(new RoomNotificationComposer("furni_placement_error", "message", "${room.error.cant_set_item}"));
            }
        }
        else if (item.IsWallItem) {
            var correctedData = new string[data.Length - 1];

            for (var i = 1; i < data.Length; i++) {
                correctedData[i - 1] = data[i];
            }

            var wallPos = room.GetRoomItemHandler().WallPositionCheck(string.Join(" ", correctedData));

            if (wallPos != null) {
                item.WallCoordinates = wallPos;

                // A wall furni has no tile. The plugins get the furni's own x and y, as in the placed event.
                if (room.Plugins?.FurniPlacing(session.GetHabbo(), room, item.Definition, item.GetX, item.GetY, item.Rotation) == false) {
                    session.Send(new RoomNotificationComposer("furni_placement_error", "message", "${room.error.cant_set_item}"));

                    return;
                }

                try {
                    if (room.GetRoomItemHandler().SetWallItem(session, item)) {
                        inventory.Furniture.RemoveItem(itemId);
                        session.Send(new FurniListRemoveComposer(itemId));

                        if (session.GetHabbo().Id == room.OwnerId) {
                            achievements.ProgressAchievement(session, "ACH_RoomDecoFurniCount", 1);
                        }

                        rewardTracks.Progress(session, RewardTrackActions.PlaceItem);
                    }
                }
                catch (Exception exception) {
                    logger.LogError(exception, "Failed to place wall item {ItemId} in room {RoomId}", item.Id, room.Id);
                    session.Send(new RoomNotificationComposer("furni_placement_error", "message", "${room.error.cant_set_item}"));
                }
            }
            else {
                session.Send(new RoomNotificationComposer("furni_placement_error", "message", "${room.error.cant_set_item}"));
            }
        }
    }
    public void MoveWall(Room room, GameClient session, uint itemId, string location)
    {
        if (!ReferenceEquals(session.GetHabbo().CurrentRoom, room) || !room.CheckRights(session)) {
            return;
        }

        var item = room.GetRoomItemHandler().GetItem(itemId);

        if (item == null || !item.IsWallItem) {
            return;
        }

        if (item.IsTemporary) {
            room.GetRoomItemHandler().MoveWallItem(item, location);

            return;
        }

        var (from, fromX, fromY) = (item.WallCoordinates, item.GetX, item.GetY);
        string? position;

        try {
            position = room.GetRoomItemHandler().WallPositionCheck($":{location.Split(':')[1]}");
        }
        catch (Exception exception) {
            logger.LogWarning(exception, "Invalid wall move for {ItemId} in {RoomId}", itemId, room.Id);

            return;
        }

        // A stopped move shows the furni at its old place again, on the screen of the mover too.
        if (position != null && position != from && room.Plugins?.FurniMoving(session.GetHabbo(), room, item, item.GetX, item.GetY, item.Rotation) == false) {
            var unchanged = RoomItemSnapshot.Capture(item);
            room.SendPacket(new ItemUpdateComposer(unchanged));
            room.SendPacket(new FurnitureMetadataComposer([unchanged]));

            return;
        }

        item.WallCoordinates = position;

        room.GetRoomItemHandler().UpdateItem(item);
        var furnitureSnapshot = RoomItemSnapshot.Capture(item);
        room.SendPacket(new ItemUpdateComposer(furnitureSnapshot));
        room.SendPacket(new FurnitureMetadataComposer([furnitureSnapshot]));

        if (item.WallCoordinates != from) {
            room.Plugins?.FurniMoved(session.GetHabbo(), room, item, fromX, fromY);
        }
    }

    public void PlaceSticky(Room room, GameClient session, uint itemId, string location)
    {
        var habbo = session.GetHabbo();

        if (!ReferenceEquals(habbo.CurrentRoom, room) || !room.CheckRights(session)) {
            return;
        }

        // The sticky note comes out of the loaded inventory, so nothing is placed without one.
        if (habbo.Inventory is not { } inventory || inventory.Furniture.GetItem(itemId) is not { } item) {
            return;
        }

        if (!item.TryReserve()) {
            return;
        }

        try {
            if (habbo.WalletClosed || !ReferenceEquals(inventory.Furniture.GetItem(itemId), item)) {
                return;
            }

            var position = room.GetRoomItemHandler().WallPositionCheck($":{location.Split(':')[1]}");
            var placed = item.ToRoomObject(habbo);
            placed.WallCoordinates = position;

            if (room.Plugins?.FurniPlacing(habbo, room, placed.Definition, placed.GetX, placed.GetY, placed.Rotation) == false) {
                return;
            }

            if (room.GetRoomItemHandler().SetWallItem(session, placed)) {
                inventory.Furniture.RemoveItem(itemId);
                session.Send(new FurniListRemoveComposer(itemId));
            }
        }
        catch (Exception exception) {
            logger.LogError(exception, "Unable to place sticky {ItemId} for {UserId} in {RoomId}", itemId, habbo.Id, room.Id);
        }
        finally {
            item.ReleaseReservation();
        }
    }

    public void Move(Room room, GameClient session, uint itemId, int x, int y, int rotation)
    {
        if (itemId == 0) {
            return;
        }

        Item item;

        if (room.Group != null) {
            if (!room.CheckRights(session, false, true)) {
                item = room.GetRoomItemHandler().GetItem(itemId);

                if (item == null || item.IsTemporary) {
                    return;
                }

                var furnitureSnapshot = RoomItemSnapshot.Capture(item);
                session.Send(new ObjectUpdateComposer(furnitureSnapshot));
                session.Send(new FurnitureMetadataComposer([furnitureSnapshot]));

                return;
            }
        }
        else {
            if (!room.CheckRights(session)) {
                return;
            }
        }

        item = room.GetRoomItemHandler().GetItem(itemId);

        // A visitor with rights is offered Move and Rotate on a copy placed by Place Furni, and the move is applied; without rights nothing is offered.
        if (item == null || item.IsTemporary && !room.GetRoomItemHandler().OwnsTemporary(item)) {
            return;
        }

        var height = BuildHeight(room, session, item, x, y, rotation);

        if (item.IsTemporary) {
            if (!MayMove(room, session, item, x, y, rotation, height) || !room.GetRoomItemHandler().SetFloorItem(session, item, x, y, rotation, false, false, true, height: height)) {
                ShowWhereItIs(room, item);
            }

            return;
        }

        if (!MayMove(room, session, item, x, y, rotation, height)) {
            ShowWhereItIs(room, item);
            session.Send(new RoomNotificationComposer("furni_placement_error", "message", "${room.error.cant_set_item}"));

            return;
        }

        var moved = x != item.GetX || y != item.GetY;
        var rotated = rotation != item.Rotation;

        if (moved) {
            quests.ProgressUserQuest(session, QuestType.FurniMove);
        }

        if (rotated) {
            quests.ProgressUserQuest(session, QuestType.FurniRotate);
        }

        if (!room.GetRoomItemHandler().SetFloorItem(session, item, x, y, rotation, false, false, true, height: height)) {
            ShowWhereItIs(room, item);

            // A refused move or rotation also shows the mover the placement error.
            session.Send(new RoomNotificationComposer("furni_placement_error", "message", "${room.error.cant_set_item}"));

            return;
        }

        if (moved) {
            rewardTracks.Progress(session, RewardTrackActions.MoveItem);
        }

        if (rotated) {
            rewardTracks.Progress(session, RewardTrackActions.RotateItem);
        }

        if (item.GetZ >= 0.1) {
            quests.ProgressUserQuest(session, QuestType.FurniStack);
        }
    }

    public FurniRefusal PlaceForPlugin(Room room, GameClient session, uint definitionId, int x, int y, int rotation, string state, double? height) =>
        throw new NotImplementedException();

    public FurniRefusal MoveForPlugin(Room room, GameClient session, uint itemId, int x, int y, int rotation) => throw new NotImplementedException();

    // The plugins see only a placement or a move that the hotel allows now. The placement checks the tile again.
    private static bool MayPlaceFloor(Room room, GameClient session, Item item, int x, int y, int rotation, double height) =>
        room.Plugins is not { } plugins || !plugins.Asks(PluginQuestion.FurniPlacing)
        || !room.GetRoomItemHandler().AllowsFloorItem(session, item, x, y, rotation, true, height)
        || plugins.FurniPlacing(session.GetHabbo(), room, item.Definition, x, y, rotation);

    private static bool MayMove(Room room, GameClient session, Item item, int x, int y, int rotation, double height) =>
        room.Plugins is not { } plugins || !plugins.Asks(PluginQuestion.FurniMoving) || (x, y, rotation) == (item.GetX, item.GetY, item.Rotation)
        || !room.GetRoomItemHandler().AllowsFloorItem(session, item, x, y, rotation, false, height)
        || plugins.FurniMoving(session.GetHabbo(), room, item, x, y, rotation);

    // The client moves the furni at once when the player drags it, so a move that does not happen sends the furni back.
    private static void ShowWhereItIs(Room room, Item item)
    {
        var furnitureSnapshot = RoomItemSnapshot.Capture(item);
        room.SendPacket(new ObjectUpdateComposer(furnitureSnapshot));
        room.SendPacket(new FurnitureMetadataComposer([furnitureSnapshot]));
    }

    // The :bh height, never below the floor under the item's footprint; -1 keeps normal stacking.
    private static double BuildHeight(Room room, GameClient session, Item item, int x, int y, int rotation)
    {
        if (room.GetRoomUserManager().GetRoomUserByHabbo(session.GetHabbo().Id)?.BuildHeight is not { } height) {
            return -1;
        }

        var map = room.GetGameMap();
        var footprint = Gamemap.GetAffectedTiles(item.Definition.Length, item.Definition.Width, x, y, rotation).Values
            .Select(tile => (X: tile.X, Y: tile.Y)).Append((X: x, Y: y)).ToArray();

        // An off-map tile is refused by the placement itself.
        if (footprint.Any(tile => !map.ValidTile(tile.X, tile.Y))) {
            return -1;
        }

        return MagicTileHeight.Clamp(height, footprint.Max(tile => (double)map.Model.SqFloorHeight[tile.X, tile.Y]));
    }

}
