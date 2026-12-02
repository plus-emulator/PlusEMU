namespace Plus.Plugin.Testing;

/// <summary>A room of the fake hotel. It is a list of furni and avatars that a test fills, not a room engine.</summary>
public sealed class FakeRoom
{
    internal FakeRoom(RoomInfo info, int width, int length)
    {
        Info = info;
        Width = width;
        Length = length;
    }

    public RoomInfo Info { get; internal set; }
    public int Width { get; }
    public int Length { get; }

    /// <summary>False for a room that exists and is not loaded. A snapshot, a batch and a trigger need a loaded room.</summary>
    public bool Loaded { get; set; } = true;

    public List<FurniInfo> Furni { get; } = [];
    public List<AvatarInfo> Avatars { get; } = [];

    /// <summary>Players who have rights in the room. The owner always has them.</summary>
    public HashSet<PlayerId> Rights { get; } = [];

    /// <summary>Furni that a room copy leaves out, such as furni that can be exchanged for currency, limited furni or furni with linked data.</summary>
    public HashSet<FurniId> LeftOutOnCopy { get; } = [];

    public bool GameRunning { get; set; }
    public List<TeamInfo> Teams { get; } = [];
}

public sealed record FiredTrigger(RoomId RoomId, string Trigger, AvatarId? Avatar, FurniId? Furni, int Key);

public sealed record SentPlayer(PlayerId Player, RoomId Room);

/// <summary>The rooms and furniture definitions of the fake hotel, with the checks of the emulator. Plugin code sees it as <see cref="IRooms"/> and <see cref="IFurniDirectory"/>.</summary>
public sealed class FakeRooms : IRooms, IFurniDirectory
{
    private readonly FakeHotel _hotel;

    internal FakeRooms(FakeHotel hotel) => _hotel = hotel;

    public IReadOnlyList<FakeRoom> All => throw new NotImplementedException();
    public IReadOnlyList<FurniDefinition> Definitions => throw new NotImplementedException();

    /// <summary>The triggers that plugin code fired with <see cref="FireTriggerAsync{TTrigger}"/>.</summary>
    public IReadOnlyList<FiredTrigger> Fired => throw new NotImplementedException();

    /// <summary>The players that plugin code sent to a room with <see cref="SendPlayerAsync"/>.</summary>
    public IReadOnlyList<SentPlayer> Sent => throw new NotImplementedException();

    /// <summary>Adds a loaded room. Every tile of it is walkable, with height 0.</summary>
    public FakeRoom AddRoom(RoomInfo room, int width = 10, int length = 10) => throw new NotImplementedException();

    public FurniDefinition AddDefinition(FurniDefinition definition) => throw new NotImplementedException();

    public ValueTask<RoomInfo?> FindAsync(RoomId roomId) => throw new NotImplementedException();
    public ValueTask<RoomSnapshot?> SnapshotAsync(RoomId roomId) => throw new NotImplementedException();
    public ValueTask<BatchResult> PlaceAsync(RoomId roomId, PlayerId playerId, IReadOnlyList<FurniToPlace> furni) => throw new NotImplementedException();
    public ValueTask<BatchResult> MoveAsync(RoomId roomId, PlayerId playerId, IReadOnlyList<FurniToMove> furni) => throw new NotImplementedException();
    public ValueTask<BatchResult> PickUpAsync(RoomId roomId, PlayerId playerId, IReadOnlyList<FurniId> furniIds) => throw new NotImplementedException();
    public ValueTask<RoomId> CreateAsync(PlayerId ownerId, string name, string model) => throw new NotImplementedException();
    public ValueTask<RoomCopyResult> CopyAsync(RoomId roomId, RoomCopyOptions options) => throw new NotImplementedException();
    public ValueTask SetOwnerAsync(RoomId roomId, PlayerId newOwnerId) => throw new NotImplementedException();
    public ValueTask SendPlayerAsync(PlayerId playerId, RoomId roomId) => throw new NotImplementedException();
    public ValueTask FireTriggerAsync<TTrigger>(RoomId roomId, AvatarId? avatar = null, FurniId? furniId = null, int key = 0) where TTrigger : IWiredTrigger => throw new NotImplementedException();
    public ValueTask<FurniDefinition?> FindAsync(int definitionId) => throw new NotImplementedException();
    public ValueTask<FurniDefinition?> FindAsync(string itemName) => throw new NotImplementedException();
}
