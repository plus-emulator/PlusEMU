namespace Plus.Plugin;

/// <summary>One room as data, at one moment.</summary>
public sealed record RoomSnapshot(
    RoomInfo Room,
    int Width,
    int Length,
    IReadOnlyList<TileInfo> Tiles,
    IReadOnlyList<AvatarInfo> Avatars,
    IReadOnlyList<FurniInfo> Furni,
    bool GameRunning,
    IReadOnlyList<TeamInfo> Teams);

/// <param name="Height">The height of the floor, without furni.</param>
public sealed record TileInfo(Tile Tile, double Height, bool Walkable);

/// <summary>One furni to place for a player. The emulator takes an item with this definition from the player's inventory.</summary>
/// <param name="State">A number state that the furni has, such as "1". Empty keeps the state of the item.</param>
/// <param name="Height">The height in the room. Null puts the furni on top of what is on the tile.</param>
public sealed record FurniToPlace(int DefinitionId, Tile Tile, int Rotation, string State = "", double? Height = null);

/// <summary>One furni to move in the room.</summary>
public sealed record FurniToMove(FurniId FurniId, Tile Tile, int Rotation)
{
    /// <summary>A number state that the furni has, such as "1". Empty keeps the state of the furni.</summary>
    public string State { get; init; } = "";

    /// <summary>The height in the room. Null puts the furni on top of what is on the tile.</summary>
    public double? Height { get; init; }
}

/// <summary>How many of a batch worked, and the reason for each one that did not.</summary>
public sealed record BatchResult(int Done, IReadOnlyList<string> Failures);

public sealed record RoomCopyOptions(PlayerId NewOwnerId, string Name, bool WithFurni);

/// <param name="FurniLeftOut">The furni that the copy rules left out, Wired boxes included.</param>
public sealed record RoomCopyResult(RoomId Room, int FurniCopied, int FurniLeftOut);

public interface IRooms
{
    ValueTask<RoomInfo?> FindAsync(RoomId roomId);

    /// <summary>Reads a whole room in one call. The room must be loaded.</summary>
    ValueTask<RoomSnapshot?> SnapshotAsync(RoomId roomId);

    /// <summary>
    /// Places furni from a player's inventory, in the order of the list. The emulator applies the same rules as for the player.
    /// A furni that the player has no item for fails.
    /// </summary>
    ValueTask<BatchResult> PlaceAsync(RoomId roomId, PlayerId playerId, IReadOnlyList<FurniToPlace> furni);

    ValueTask<BatchResult> MoveAsync(RoomId roomId, PlayerId playerId, IReadOnlyList<FurniToMove> furni);

    /// <summary>Picks furni up. Each furni goes back to the inventory of its owner. The player needs rights in the room for the furni of other players.</summary>
    ValueTask<BatchResult> PickUpAsync(RoomId roomId, PlayerId playerId, IReadOnlyList<FurniId> furniIds);

    /// <summary>Creates a room for a player and returns its id.</summary>
    ValueTask<RoomId> CreateAsync(PlayerId ownerId, string name, string model);

    /// <summary>
    /// Copies a room. Furni that can be exchanged for currency and limited furni are left out,
    /// unless the hotel owner switched that off. Wired boxes and furni with linked data, such as teleporters and trophies,
    /// are always left out. A room with a floor plan of its own gives the copy its own copy of that floor plan.
    /// </summary>
    ValueTask<RoomCopyResult> CopyAsync(RoomId roomId, RoomCopyOptions options);

    ValueTask SetOwnerAsync(RoomId roomId, PlayerId newOwnerId);

    /// <summary>Sends an avatar of a player to a room.</summary>
    ValueTask SendPlayerAsync(PlayerId playerId, RoomId roomId);

    /// <summary>Fires a plugin trigger in a room, for code that runs on the plugin's queue.</summary>
    ValueTask FireTriggerAsync<TTrigger>(RoomId roomId, AvatarId? avatar = null, FurniId? furniId = null, int key = 0) where TTrigger : IWiredTrigger;
}
