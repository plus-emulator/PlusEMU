using Plus.Plugin;
using Plus.Plugin.Protocol;

namespace Plus.PluginHost;

/// <summary>The rooms API of one plugin. Each call goes to the emulator, which checks it like a request of a client.</summary>
internal sealed class HostRooms(PluginInstance plugin) : IRooms
{
    public async ValueTask<RoomInfo?> FindAsync(RoomId roomId) =>
        await plugin.OrNothingAsync(CallKind.RoomFind, WireCodec.Encode(new RoomQuery(roomId.Value))) is { } answer ? Room(WireCodec.Decode<RoomRow>(answer)) : null;

    public async ValueTask<RoomSnapshot?> SnapshotAsync(RoomId roomId)
    {
        if (await plugin.OrNothingAsync(CallKind.RoomSnapshot, WireCodec.Encode(new RoomQuery(roomId.Value))) is not { } answer) {
            return null;
        }

        var room = WireCodec.Decode<RoomSnapshotRow>(answer);

        return new(Room(room.Room), room.Width, room.Length,
            [.. room.Tiles.Select(tile => new TileInfo(new(tile.X, tile.Y), tile.Height, tile.Walkable))],
            [.. room.Avatars.Select(WiredBoxes.Avatar)],
            [.. room.Furni.Select(WiredBoxes.Furni)],
            room.GameRunning,
            [.. room.Teams.Select(team => new TeamInfo(WiredBoxes.Team(team.Team), team.Score, [.. team.Members.Select(id => new AvatarId(id))]))]);
    }

    public async ValueTask<BatchResult> PlaceAsync(RoomId roomId, PlayerId playerId, IReadOnlyList<FurniToPlace> furni) =>
        Result(await plugin.CallAsync(CallKind.RoomPlace, WireCodec.Encode(new FurniPlaceBatch(roomId.Value, playerId.Value,
            [.. furni.Select(item => new FurniPlaceRow(item.DefinitionId, item.Tile.X, item.Tile.Y, item.Rotation, item.State ?? "", item.Height.HasValue, item.Height ?? 0))]))));

    public async ValueTask<BatchResult> MoveAsync(RoomId roomId, PlayerId playerId, IReadOnlyList<FurniToMove> furni) =>
        Result(await plugin.CallAsync(CallKind.RoomMove, WireCodec.Encode(new FurniMoveBatch(roomId.Value, playerId.Value,
            [.. furni.Select(item => new FurniMoveRow(item.FurniId.Value, item.Tile.X, item.Tile.Y, item.Rotation, item.State ?? "", item.Height.HasValue, item.Height ?? 0))]))));

    public async ValueTask<BatchResult> PickUpAsync(RoomId roomId, PlayerId playerId, IReadOnlyList<FurniId> furniIds) =>
        Result(await plugin.CallAsync(CallKind.RoomPickUp, WireCodec.Encode(new FurniPickUpBatch(roomId.Value, playerId.Value, [.. furniIds.Select(id => id.Value)]))));

    public async ValueTask<RoomId> CreateAsync(PlayerId ownerId, string name, string model) =>
        new(WireCodec.Decode<RoomQuery>(await plugin.CallAsync(CallKind.RoomCreate, WireCodec.Encode(new RoomCreation(ownerId.Value, name ?? "", model ?? "")))).RoomId);

    public async ValueTask<RoomCopyResult> CopyAsync(RoomId roomId, RoomCopyOptions options)
    {
        var copy = WireCodec.Decode<RoomCopyAnswer>(await plugin.CallAsync(CallKind.RoomCopy,
            WireCodec.Encode(new RoomCopyRequest(roomId.Value, options.NewOwnerId.Value, options.Name ?? "", options.WithFurni))));

        return new(new(copy.RoomId), copy.FurniCopied, copy.FurniLeftOut);
    }

    public async ValueTask SetOwnerAsync(RoomId roomId, PlayerId newOwnerId) =>
        await plugin.CallAsync(CallKind.RoomSetOwner, WireCodec.Encode(new RoomOwnerChange(roomId.Value, newOwnerId.Value)));

    public async ValueTask SendPlayerAsync(PlayerId playerId, RoomId roomId) =>
        await plugin.CallAsync(CallKind.RoomSendPlayer, WireCodec.Encode(new PlayerSend(playerId.Value, roomId.Value)));

    public async ValueTask<IReadOnlyList<AvatarId>> AddTemporaryAvatarsAsync(RoomId roomId, IReadOnlyList<TemporaryAvatar> avatars, Tile? tile = null, int rotation = 0)
    {
        var rows = avatars.Select(avatar => new TemporaryAvatarRow((byte)avatar.Kind, avatar.Name ?? "", avatar.Look ?? "", avatar.Gender ?? "", avatar.OnHorse)).ToArray();
        var answer = await plugin.CallAsync(CallKind.RoomAddAvatars,
            WireCodec.Encode(new TemporaryAvatarAdd(roomId.Value, tile.HasValue, tile?.X ?? 0, tile?.Y ?? 0, rotation, rows)));

        return [.. WireCodec.Decode<TemporaryAvatarIds>(answer).Ids.Select(id => new AvatarId(id))];
    }

    public async ValueTask<int> RemoveTemporaryAvatarsAsync(RoomId roomId, IReadOnlyList<AvatarId>? avatars = null) =>
        WireCodec.Decode<TemporaryAvatarCount>(await plugin.CallAsync(CallKind.RoomRemoveAvatars,
            WireCodec.Encode(new TemporaryAvatarRemove(roomId.Value, avatars == null, [.. avatars?.Select(avatar => avatar.Value) ?? []])))).Count;

    public async ValueTask<BatchResult> OrderTemporaryAvatarsAsync(RoomId roomId, IReadOnlyList<TemporaryAvatarOrder> orders) =>
        Result(await plugin.CallAsync(CallKind.RoomOrderAvatars, WireCodec.Encode(new TemporaryAvatarOrderBatch(roomId.Value,
            [.. orders.Select(order => new TemporaryAvatarOrderRow(order.Avatar.Value, order.WalkTo.HasValue, order.WalkTo?.X ?? 0, order.WalkTo?.Y ?? 0, order.Say ?? ""))]))));

    public async ValueTask FireTriggerAsync<TTrigger>(RoomId roomId, AvatarId? avatar = null, FurniId? furniId = null, int key = 0) where TTrigger : IWiredTrigger
    {
        var name = plugin.TriggerName(typeof(TTrigger))
            ?? throw new InvalidOperationException($"{typeof(TTrigger).Name} is no Wired trigger of this plugin. A plugin fires only its own triggers.");

        await plugin.CallAsync(CallKind.WiredFireTrigger, WireCodec.Encode(new WiredTriggerFire(roomId.Value, name, avatar?.Value ?? 0, furniId?.Value ?? 0, key)));
    }

    /// <summary>Each failure starts with the place of the furni in the list, from 0, so the plugin knows exactly which furni were not done.</summary>
    private static BatchResult Result(byte[] body)
    {
        var answer = WireCodec.Decode<BatchAnswer>(body);

        return new(answer.Done, [.. answer.Failures.Select(failure => $"{failure.Index}: {failure.Reason}")]);
    }

    private static RoomInfo Room(RoomRow room) => new(new(room.Id), room.Name, new(room.OwnerId), room.OwnerName);
}

/// <summary>The furniture definitions of the hotel, as one plugin reads them.</summary>
internal sealed class HostFurniDirectory(PluginInstance plugin) : IFurniDirectory
{
    public async ValueTask<FurniDefinition?> FindAsync(int definitionId) => definitionId <= 0 ? null : Definition(await FindAsync(definitionId, ""));

    public async ValueTask<FurniDefinition?> FindAsync(string itemName) => string.IsNullOrEmpty(itemName) ? null : Definition(await FindAsync(0, itemName));

    private ValueTask<byte[]?> FindAsync(int id, string itemName) => plugin.OrNothingAsync(CallKind.FurniDefinition, WireCodec.Encode(new FurniDefinitionQuery(id, itemName)));

    private static FurniDefinition? Definition(byte[]? answer)
    {
        if (answer == null) {
            return null;
        }

        var row = WireCodec.Decode<FurniDefinitionSnapshot>(answer);

        return new(row.Id, row.ItemName, row.PublicName, row.Kind == 1 ? FurniKind.Wall : FurniKind.Floor, row.ClientId, row.InteractionName,
            row.Width, row.Length, row.Height, row.CanStack, row.CanWalk, row.CanSit);
    }
}

internal static class HostCalls
{
    /// <summary>A room or definition that does not exist is no error for the plugin. It gets null.</summary>
    public static async ValueTask<byte[]?> OrNothingAsync(this PluginInstance plugin, CallKind kind, byte[] body)
    {
        try {
            return await plugin.CallAsync(kind, body);
        }
        catch (PluginCallException e) when (e.Error == CallError.NotFound) {
            return null;
        }
    }
}
