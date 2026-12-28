using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Items.Wired.Plugins;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

// The rooms API of plugins. Each call uses the hotel service that does the same thing for a player.
internal sealed partial class HotelPluginEnvironment
{
    private const string NotInThisRoom = "The player is not in this room.";
    private const string RoomClosed = "The room was closed.";
    private const string HotelFailed = "The hotel could not do this for this furni.";
    private static readonly CallOutcome RoomNotLoaded = new(CallStatus.NotFound, "The room is not loaded.");

    public IRoomDataLoader? RoomData { get; init; }
    public IRoomItemPlacementService? Placement { get; init; }
    public IRoomItemPickupService? Pickup { get; init; }

    public IInventoryClearService? InventoryDelete { get; init; }
    public IRoomCreationService? Creation { get; init; }
    public IRoomCopyService? Copier { get; init; }
    public IRoomOwnerService? Owners { get; init; }

    public Task<RoomRow?> FindRoomAsync(int roomId) =>
        Task.FromResult<RoomRow?>(roomId > 0 && RoomData != null && RoomData.TryGetData((uint)roomId, out var data) ? Row(data) : null);

    public Task<RoomSnapshotRow?> SnapshotRoomAsync(int roomId)
    {
        if (roomId <= 0 || Rooms == null || !Rooms.TryGetRoom((uint)roomId, out var room)) {
            return Task.FromResult<RoomSnapshotRow?>(null);
        }

        RoomSnapshotRow? snapshot = null;
        room.RunOutsidePass(() => snapshot = Snapshot(room));

        return Task.FromResult(snapshot);
    }

    private static RoomSnapshotRow Snapshot(Room room)
    {
        var map = room.GetGameMap();
        var model = map.Model;
        var tiles = new List<TileRow>();

        for (var y = 0; y < model.MapSizeY; y++) {
            for (var x = 0; x < model.MapSizeX; x++) {
                if (model.SqState[x, y] != SquareState.Blocked) {
                    tiles.Add(new(x, y, model.SqFloorHeight[x, y], map.SquareIsOpen(x, y, false)));
                }
            }
        }

        var users = room.GetRoomUserManager().GetRoomUsers().OrderBy(user => user.VirtualId).ToList();
        var points = room.GetGameManager().Points;

        // Furni of Wired copies are not stored, and a furni whose ids do not fit the SDK is left out, as in events.
        return new(Row(room.Data), model.MapSizeX, model.MapSizeY, [.. tiles],
            [.. users.Select(WiredPluginBox.Avatar)],
            [.. room.GetRoomItemHandler().GetWallAndFloor.Where(item => !item.IsTemporary && item.Id <= int.MaxValue && item.Definition.Id <= int.MaxValue)
                .OrderBy(item => item.Id).Select(GamePlugins.Furni)],
            WiredGameState.GameRunning(room),
            [.. Enumerable.Range(1, 4).Select(team => new WiredTeam((byte)team, team < points.Length ? points[team] : 0,
                [.. users.Where(user => (int)user.Team == team).Select(user => user.VirtualId)]))]);
    }

    private static RoomRow Row(RoomData data) => new((int)data.Id, data.Name ?? "", data.OwnerId, data.OwnerName ?? "");

    public Task<(CallOutcome Outcome, BatchAnswer Answer)> PlaceFurniAsync(FurniPlaceBatch batch) => BatchAsync(batch.RoomId, batch.PlayerId, Placement, batch.Furni,
        (room, client, furni) => Reason(Placement!.PlaceForPlugin(room, client, (uint)furni.DefinitionId, furni.X, furni.Y, furni.Rotation, furni.State, furni.HasHeight ? furni.Height : null)));

    public Task<(CallOutcome Outcome, BatchAnswer Answer)> MoveFurniAsync(FurniMoveBatch batch) => BatchAsync(batch.RoomId, batch.PlayerId, Placement, batch.Furni,
        (room, client, furni) => Reason(Placement!.MoveForPlugin(room, client, (uint)furni.FurniId, furni.X, furni.Y, furni.Rotation, furni.State, furni.HasHeight ? furni.Height : null)));

    public Task<(CallOutcome Outcome, BatchAnswer Answer)> PickUpFurniAsync(FurniPickUpBatch batch) => BatchAsync(batch.RoomId, batch.PlayerId, Pickup, batch.FurniIds, (room, client, id) =>
    {
        if (room.GetRoomItemHandler().GetItem((uint)id) is not { IsTemporary: false } item) {
            return Reason(FurniRefusal.NotInRoom);
        }

        var wired = room.GetWired();

        // A player confirms first that the variables of the box go away with it.
        if (wired.StoresVariableData(item)) {
            return "A Wired box that keeps variables is picked up only by a player, who confirms it.";
        }

        var connector = wired.IsTextConnector(item);

        if (!Pickup!.TryPickUpForPlugin(client, (uint)id)) {
            return "The player may not pick up this furni.";
        }

        if (connector) {
            wired.TextConnectorPickedUp(item);
        }

        return null;
    });

    /// <summary>
    /// Runs each furni of a batch on a pass of the room of its own, like a room tick, so a call never holds the room for long.
    /// The answer has the place in the list and the reason of each furni that was not done.
    /// </summary>
    private async Task<(CallOutcome Outcome, BatchAnswer Answer)> BatchAsync<T>(int roomId, int playerId, object? service, IReadOnlyList<T> furni, Func<Room, GameClient, T, string?> run)
    {
        if (service == null || Rooms == null) {
            return (CallStatus.Unavailable, default);
        }

        if (roomId <= 0 || !Rooms.TryGetRoom((uint)roomId, out var room)) {
            return (RoomNotLoaded, default);
        }

        if (_clients.GetClientByUserId(playerId) is not { } client || client.GetHabbo() is not { } habbo) {
            return (NotOnline, default);
        }

        if (!ReferenceEquals(habbo.CurrentRoom, room)) {
            return (new(CallStatus.Invalid, NotInThisRoom), default);
        }

        var failures = new List<BatchFailure>();

        for (var index = 0; index < furni.Count; index++) {
            // Other work of the room, such as its tick, gets the room between two furni.
            await Task.Yield();
            var next = furni[index];
            var reason = RoomClosed;

            try {
                room.RunOutsidePass(() =>
                {
                    reason = HotelFailed;
                    reason = ReferenceEquals(client.GetHabbo()?.CurrentRoom, room) ? run(room, client, next) : NotInThisRoom;
                });
            }
            catch (RoomBusyException) {
                // Each of the others would wait just as long.
                failures.AddRange(Enumerable.Range(index, furni.Count - index).Select(left => new BatchFailure(left, PluginManager.RoomBusy)));

                break;
            }

            if (reason != null) {
                failures.Add(new(index, reason));
            }
        }

        return (CallStatus.Ok, new(furni.Count - failures.Count, [.. failures]));
    }

    private static string? Reason(FurniRefusal refusal) => refusal switch
    {
        FurniRefusal.None => null,
        FurniRefusal.NoRights => "The player has no rights for furni in this room.",
        FurniRefusal.RoomFull => "The room has as many furni as it may have.",
        FurniRefusal.NotInInventory => "The player has no furni with this definition in the inventory.",
        FurniRefusal.ExchangeElsewhere => "A furni that can be exchanged for currency goes only in a room of its owner.",
        FurniRefusal.OneMoodlight or FurniRefusal.OneToner or FurniRefusal.TypeLimit or FurniRefusal.OneHopper => "The room may have only one furni of this kind.",
        FurniRefusal.NotHere => "The furni does not fit there.",
        FurniRefusal.WallFurni => "A wall furni has no tile, so a plugin cannot place or move it.",
        FurniRefusal.State => "The state must be a number state of the furni, and the furni in the inventory must have a number state.",
        FurniRefusal.NotInRoom => "The furni is not in this room.",
        _ => "The hotel did not take this furni right now.",
    };

    public async Task<(CallOutcome Outcome, int RoomId)> CreateRoomAsync(RoomCreation creation)
    {
        if (Creation == null) {
            return (CallStatus.Unavailable, 0);
        }

        if (OwnerOf(creation.OwnerId) is not { } owner) {
            return (CallStatus.NotFound, 0);
        }

        var created = await Creation.CreateFor(owner, new(creation.Name, "", creation.Model, 0, 0, 0));

        return created.Room is { } room ? (CallStatus.Ok, (int)room.Id) : (Refused(created), 0);
    }

    public async Task<(CallOutcome Outcome, RoomCopyAnswer Answer)> CopyRoomAsync(RoomCopyRequest request, bool keepValuables)
    {
        if (Copier == null) {
            return (CallStatus.Unavailable, default);
        }

        if (OwnerOf(request.NewOwnerId) is not { } owner) {
            return (CallStatus.NotFound, default);
        }

        var copy = await Copier.Copy((uint)request.RoomId, owner, request.Name, request.WithFurni, keepValuables);

        if (!copy.Found) {
            return (CallStatus.NotFound, default);
        }

        return copy.Created.Room is { } room ? (CallStatus.Ok, new((int)room.Id, copy.Copied, copy.LeftOut)) : (Refused(copy.Created), default);
    }

    private static CallOutcome Refused(RoomCreationResult result) => result.Refusal switch
    {
        RoomCreationRefusal.Name => new CallOutcome(CallStatus.Invalid, "After the word filter, a room name must still have 3 to 25 characters."),
        RoomCreationRefusal.Model => new CallOutcome(CallStatus.Invalid, "The hotel has no room model with this name that the owner may use."),
        RoomCreationRefusal.RoomLimit => new CallOutcome(CallStatus.Invalid, "The player has as many rooms as they may have."),
        _ => CallStatus.Failed,
    };

    public Task<CallOutcome> SetRoomOwnerAsync(RoomOwnerChange change)
    {
        if (Owners == null) {
            return Task.FromResult<CallOutcome>(CallStatus.Unavailable);
        }

        if (OwnerOf(change.NewOwnerId) is not { } owner) {
            return Task.FromResult<CallOutcome>(CallStatus.NotFound);
        }

        return Task.FromResult(Owners.SetOwner((uint)change.RoomId, owner) switch
        {
            RoomOwnerRefusal.None => CallStatus.Ok,
            RoomOwnerRefusal.GroupRoom => new CallOutcome(CallStatus.Invalid, "The room of a group keeps its owner."),
            _ => CallStatus.NotFound,
        });
    }

    public Task<CallOutcome> SendPlayerAsync(PlayerSend send)
    {
        if (RoomData == null) {
            return Task.FromResult<CallOutcome>(CallStatus.Unavailable);
        }

        if (_clients.GetClientByUserId(send.PlayerId)?.GetHabbo() is not { } habbo) {
            return Task.FromResult(NotOnline);
        }

        if (send.RoomId <= 0 || !RoomData.TryGetData((uint)send.RoomId, out _)) {
            return Task.FromResult(new CallOutcome(CallStatus.NotFound, "The room does not exist."));
        }

        habbo.GoToRoom((uint)send.RoomId);

        return Task.FromResult<CallOutcome>(CallStatus.Ok);
    }

    public Task<FurniDefinitionSnapshot?> FurniDefinitionAsync(int id, string itemName)
    {
        var definition = Items == null ? null : id > 0 ? Items.Items.GetValueOrDefault((uint)id) : itemName.Length > 0 ? Items.GetItemByName(itemName) : null;

        return Task.FromResult<FurniDefinitionSnapshot?>(definition == null || definition.Id > int.MaxValue ? null : new((int)definition.Id, definition.ItemName ?? "",
            definition.PublicName ?? "", definition.Type == ItemType.Wall ? (byte)1 : (byte)0, definition.SpriteId, definition.InteractionName ?? "", definition.Width,
            definition.Length, definition.Height, definition.Stackable, definition.Walkable, definition.IsSeat));
    }

    /// <summary>A player who may own a room. A player who is offline has the access of a player without rights.</summary>
    private RoomOwner? OwnerOf(int playerId)
    {
        if (playerId <= 0) {
            return null;
        }

        if (_clients.GetClientByUserId(playerId)?.GetHabbo() is { } habbo) {
            return new(habbo.Id, habbo.Username, habbo.AccountLevel, habbo.Access);
        }

        return _users?.GetUsername(playerId) is { } name ? new(playerId, name, Habbo.DefaultAccountLevel, UserAccess.Empty) : null;
    }
}
