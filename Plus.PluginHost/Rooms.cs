using Plus.Plugin;

namespace Plus.PluginHost;

/// <summary>The rooms API of one plugin. Each call goes to the emulator, which checks it like a request of a client.</summary>
internal sealed class HostRooms(PluginInstance plugin) : IRooms
{
    public ValueTask<RoomInfo?> FindAsync(RoomId roomId) => throw new NotSupportedException(PluginPlayer.NotYet);

    public ValueTask<RoomSnapshot?> SnapshotAsync(RoomId roomId) => throw new NotSupportedException(PluginPlayer.NotYet);

    public ValueTask<BatchResult> PlaceAsync(RoomId roomId, PlayerId playerId, IReadOnlyList<FurniToPlace> furni) => throw new NotSupportedException(PluginPlayer.NotYet);

    public ValueTask<BatchResult> MoveAsync(RoomId roomId, PlayerId playerId, IReadOnlyList<FurniToMove> furni) => throw new NotSupportedException(PluginPlayer.NotYet);

    public ValueTask<BatchResult> PickUpAsync(RoomId roomId, PlayerId playerId, IReadOnlyList<FurniId> furniIds) => throw new NotSupportedException(PluginPlayer.NotYet);

    public ValueTask<RoomId> CreateAsync(PlayerId ownerId, string name, string model) => throw new NotSupportedException(PluginPlayer.NotYet);

    public ValueTask<RoomCopyResult> CopyAsync(RoomId roomId, RoomCopyOptions options) => throw new NotSupportedException(PluginPlayer.NotYet);

    public ValueTask SetOwnerAsync(RoomId roomId, PlayerId newOwnerId) => throw new NotSupportedException(PluginPlayer.NotYet);

    public ValueTask SendPlayerAsync(PlayerId playerId, RoomId roomId) => throw new NotSupportedException(PluginPlayer.NotYet);

    public ValueTask FireTriggerAsync<TTrigger>(RoomId roomId, AvatarId? avatar = null, FurniId? furniId = null, int key = 0) where TTrigger : IWiredTrigger =>
        throw new NotSupportedException(PluginPlayer.NotYet);
}

/// <summary>The furniture definitions of the hotel, as one plugin reads them.</summary>
internal sealed class HostFurniDirectory(PluginInstance plugin) : IFurniDirectory
{
    public ValueTask<FurniDefinition?> FindAsync(int definitionId) => throw new NotSupportedException(PluginPlayer.NotYet);

    public ValueTask<FurniDefinition?> FindAsync(string itemName) => throw new NotSupportedException(PluginPlayer.NotYet);
}
