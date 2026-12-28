using System.Collections;
using System.Globalization;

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

    /// <summary>The words that the word filter of the room replaces.</summary>
    public RoomFilterWords FilteredWords { get; } = new();

    /// <summary>
    /// Furni that a room copy leaves out, such as furni that can be exchanged for currency, limited furni or furni with linked data.
    /// A copy always leaves Wired boxes out.
    /// </summary>
    public HashSet<FurniId> LeftOutOnCopy { get; } = [];

    public bool GameRunning { get; set; }
    public List<TeamInfo> Teams { get; } = [];

    /// <summary>The temporary avatars that plugin code added. A snapshot does not list them, as in the emulator.</summary>
    public List<FakeTemporaryAvatar> TemporaryAvatars { get; } = [];
}

/// <summary>The words of the word filter of a room. Upper and lower case count as the same.</summary>
public sealed class RoomFilterWords : IReadOnlyCollection<string>
{
    private const int LongestWord = 15;

    private readonly HashSet<string> _words = new(StringComparer.OrdinalIgnoreCase);

    public int Count => _words.Count;

    /// <summary>Adds a word of 1 to 15 characters. Returns false when the room filters it already.</summary>
    public bool Add(string word)
    {
        ArgumentException.ThrowIfNullOrEmpty(word);

        return word.Length <= LongestWord
            ? _words.Add(word)
            : throw new ArgumentException($"The word has {word.Length} characters. The limit is {LongestWord}.", nameof(word));
    }

    public bool Remove(string word) => _words.Remove(word);

    public bool Contains(string word) => _words.Contains(word);

    public void Clear() => _words.Clear();

    public IEnumerator<string> GetEnumerator() => _words.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>A temporary avatar in a fake room. A walk ends on its tile at once.</summary>
public sealed class FakeTemporaryAvatar(AvatarId id, TemporaryAvatar avatar, Tile tile)
{
    public AvatarId Id { get; } = id;
    public TemporaryAvatar Avatar { get; } = avatar;
    public Tile Tile { get; internal set; } = tile;

    /// <summary>Everything the avatar said, in order.</summary>
    public List<string> Said { get; } = [];
}

public sealed record FiredTrigger(RoomId RoomId, string Trigger, AvatarId? Avatar, FurniId? Furni, int Key);

public sealed record SentPlayer(PlayerId Player, RoomId Room);

/// <summary>The rooms and furniture definitions of the fake hotel, with the checks of the emulator. Plugin code sees it as <see cref="IRooms"/> and <see cref="IFurniDirectory"/>.</summary>
public sealed class FakeRooms : IRooms, IFurniDirectory
{
    private const int MostFurniPerBatch = 100;
    private const int HighestTileCoordinate = 1023;
    private const double HighestFurniHeight = 40.0;
    private const int LongestFurniState = 64;
    private const int LongestModelOrItemName = 100;
    private const int MostTemporaryAvatarsPerRoom = 2000;
    private const int MostTemporaryAvatarsInHotel = 4000;

    private readonly FakeHotel _hotel;
    private readonly List<FakeRoom> _rooms = [];
    private readonly List<FurniDefinition> _definitions = [];
    private readonly List<FiredTrigger> _fired = [];
    private readonly List<SentPlayer> _sent = [];

    private int _nextTemporaryId;

    internal FakeRooms(FakeHotel hotel) => _hotel = hotel;

    public IReadOnlyList<FakeRoom> All => _rooms;
    public IReadOnlyList<FurniDefinition> Definitions => _definitions;

    /// <summary>The triggers that plugin code fired with <see cref="FireTriggerAsync{TTrigger}"/>.</summary>
    public IReadOnlyList<FiredTrigger> Fired => _fired;

    /// <summary>The players that plugin code sent to a room with <see cref="SendPlayerAsync"/>.</summary>
    public IReadOnlyList<SentPlayer> Sent => _sent;

    /// <summary>Adds a loaded room. Every tile of it is walkable, with height 0.</summary>
    public FakeRoom AddRoom(RoomInfo room, int width = 10, int length = 10)
    {
        if (Room(room.Id) != null) {
            throw new ArgumentException($"The fake hotel has a room with the id {room.Id} already.", nameof(room));
        }

        var made = new FakeRoom(room, width, length);
        _rooms.Add(made);

        return made;
    }

    public FurniDefinition AddDefinition(FurniDefinition definition)
    {
        _definitions.Add(definition);

        return definition;
    }

    public async ValueTask<RoomInfo?> FindAsync(RoomId roomId)
    {
        await _hotel.CallAsync(null, false);

        return Room(roomId)?.Info;
    }

    public async ValueTask<RoomSnapshot?> SnapshotAsync(RoomId roomId)
    {
        await _hotel.CallAsync(null, false);

        if (Room(roomId) is not { Loaded: true } room) {
            return null;
        }

        var tiles = Enumerable.Range(0, room.Length).SelectMany(y => Enumerable.Range(0, room.Width).Select(x => new TileInfo(new(x, y), 0, true))).ToList();

        return new(room.Info, room.Width, room.Length, tiles, [.. room.Avatars], [.. room.Furni.OrderBy(furni => furni.Id.Value)], room.GameRunning, [.. room.Teams]);
    }

    public async ValueTask<BatchResult> PlaceAsync(RoomId roomId, PlayerId playerId, IReadOnlyList<FurniToPlace> furni)
    {
        var values = furni.All(item => item.DefinitionId > 0 && IsTile(item.Tile) && IsRotation(item.Rotation) && IsStateAndHeight(item.State, item.Height));

        return await BatchAsync(roomId, playerId, furni, values ? null
            : $"Each furni needs a definition id above zero, a tile from 0 to {HighestTileCoordinate}, a rotation from 0 to 7, a state of at most {LongestFurniState} characters and a height from 0 to 40.",
            (room, player, item) =>
            {
                if (player.Furni.GetValueOrDefault(item.DefinitionId) <= 0 || Definition(item.DefinitionId) is not { } definition) {
                    return "The player has no furni with this definition in the inventory.";
                }

                if (!HasRights(room, player)) {
                    return "The player has no rights for furni in this room.";
                }

                if (definition.Kind == FurniKind.Wall) {
                    return "A wall furni has no tile, so a plugin cannot place or move it.";
                }

                if (!IsNumberState(item.State ?? "")) {
                    return "The state must be a number state of the furni, and the furni in the inventory must have a number state.";
                }

                if (!Fits(room, item.Tile)) {
                    return "The furni does not fit there.";
                }

                var (width, length) = Turned(item.Rotation) ? (definition.Length, definition.Width) : (definition.Width, definition.Length);
                player.Furni[item.DefinitionId]--;
                player.ForgetInventoryId(item.DefinitionId);
                room.Furni.Add(new(new(NextFurniId()), definition.Id, definition.ItemName, definition.InteractionName, item.Tile, width, length, item.Height ?? 0,
                    item.Rotation, item.State ?? "", player.Id));

                return null;
            });
    }

    public async ValueTask<BatchResult> MoveAsync(RoomId roomId, PlayerId playerId, IReadOnlyList<FurniToMove> furni)
    {
        var values = furni.All(item => item.FurniId.Value > 0 && IsTile(item.Tile) && IsRotation(item.Rotation) && IsStateAndHeight(item.State, item.Height));

        return await BatchAsync(roomId, playerId, furni, values ? null
            : $"Each furni needs an id above zero, a tile from 0 to {HighestTileCoordinate}, a rotation from 0 to 7, a state of at most {LongestFurniState} characters and a height from 0 to 40.",
            (room, player, item) =>
            {
                if (!HasRights(room, player)) {
                    return "The player has no rights for furni in this room.";
                }

                var at = room.Furni.FindIndex(placed => placed.Id == item.FurniId);

                if (at < 0) {
                    return "The furni is not in this room.";
                }

                if (Definition(room.Furni[at].DefinitionId) is { Kind: FurniKind.Wall }) {
                    return "A wall furni has no tile, so a plugin cannot place or move it.";
                }

                var old = room.Furni[at];
                var state = item.State ?? "";

                if (state.Length > 0 && (!IsNumberState(state) || !IsNumberState(old.State))) {
                    return "The state must be a number state of the furni, and the furni in the inventory must have a number state.";
                }

                if (!Fits(room, item.Tile)) {
                    return "The furni does not fit there.";
                }

                var moved = old with { Tile = item.Tile, Rotation = item.Rotation, Height = item.Height ?? old.Height, State = state.Length > 0 ? state : old.State };
                room.Furni[at] = Turned(old.Rotation) == Turned(item.Rotation) ? moved : moved with { Width = old.Length, Length = old.Width };

                return null;
            });
    }

    public async ValueTask<BatchResult> PickUpAsync(RoomId roomId, PlayerId playerId, IReadOnlyList<FurniId> furniIds) =>
        await BatchAsync(roomId, playerId, furniIds, furniIds.All(id => id.Value > 0) ? null : "Each furni needs an id above zero.", (room, player, id) =>
        {
            var at = room.Furni.FindIndex(placed => placed.Id == id);

            if (at < 0) {
                return "The furni is not in this room.";
            }

            var picked = room.Furni[at];

            if (picked.OwnerId.Value <= 0 || picked.OwnerId != player.Id && !HasRights(room, player)) {
                return "The player may not pick up this furni.";
            }

            room.Furni.RemoveAt(at);

            // The furni goes back to the inventory of its owner, also when another player picks it up.
            if (_hotel.Known.FirstOrDefault(known => known.Id == picked.OwnerId) is { } owner) {
                owner.Furni[picked.DefinitionId] = owner.Furni.GetValueOrDefault(picked.DefinitionId) + 1;
            }

            return null;
        });

    public async ValueTask<RoomId> CreateAsync(PlayerId ownerId, string name, string model)
    {
        await _hotel.CallAsync(null, false);
        CheckRoomName(name ?? "");

        if ((model ?? "").Length is 0 or > LongestModelOrItemName) {
            throw new PluginCallException(CallError.Invalid, "The hotel has no room model with this name.");
        }

        var owner = Owner(ownerId);
        var room = AddRoom(new(NextRoomId(), name!, owner.Id, owner.Name));
        room.Loaded = false;

        return room.Info.Id;
    }

    public async ValueTask<RoomCopyResult> CopyAsync(RoomId roomId, RoomCopyOptions options)
    {
        await _hotel.CallAsync(null, false);
        CheckRoomName(options.Name ?? "");
        var owner = Owner(options.NewOwnerId);
        var source = roomId.Value > 0 ? Room(roomId) : null;

        if (source == null) {
            throw new PluginCallException(CallError.NotFound, "The room does not exist.");
        }

        var copy = AddRoom(new(NextRoomId(), options.Name!, owner.Id, owner.Name), source.Width, source.Length);
        copy.Loaded = false;
        var furni = options.WithFurni ? source.Furni : [];

        foreach (var item in furni.Where(item => !source.LeftOutOnCopy.Contains(item.Id) && !_hotel.IsWiredBox(item.InteractionName))) {
            copy.Furni.Add(item with { Id = new(NextFurniId()), OwnerId = owner.Id });
        }

        return new(copy.Info.Id, copy.Furni.Count, furni.Count - copy.Furni.Count);
    }

    public async ValueTask SetOwnerAsync(RoomId roomId, PlayerId newOwnerId)
    {
        await _hotel.CallAsync(null, false);
        var owner = Owner(newOwnerId);

        if (roomId.Value <= 0 || Room(roomId) is not { } room) {
            throw new PluginCallException(CallError.NotFound, "The room does not exist.");
        }

        room.Info = room.Info with { OwnerId = owner.Id, OwnerName = owner.Name };
    }

    public async ValueTask SendPlayerAsync(PlayerId playerId, RoomId roomId)
    {
        await _hotel.CallAsync(null, false);

        if (_hotel.Known.FirstOrDefault(player => player.Id == playerId) is not { IsOnline: true }) {
            throw new PluginCallException(CallError.NotFound, "The player is not online.");
        }

        if (roomId.Value <= 0 || Room(roomId) == null) {
            throw new PluginCallException(CallError.NotFound, "The room does not exist.");
        }

        _sent.Add(new(playerId, roomId));
    }

    public async ValueTask<IReadOnlyList<AvatarId>> AddTemporaryAvatarsAsync(RoomId roomId, IReadOnlyList<TemporaryAvatar> avatars, Tile? tile = null, int rotation = 0)
    {
        await _hotel.CallAsync(null, false);

        if (avatars.Count is < 1 or > MostFurniPerBatch) {
            throw new PluginCallException(CallError.Invalid, $"A batch has 1 to {MostFurniPerBatch} avatars.");
        }

        if (tile is { } at && (!IsTile(at) || !IsRotation(rotation))) {
            throw new PluginCallException(CallError.Invalid, $"The tile must be from 0 to {HighestTileCoordinate} and the rotation from 0 to 7.");
        }

        if (!avatars.All(avatar => avatar.Kind is TemporaryAvatarKind.Player or TemporaryAvatarKind.Bot && (avatar.Name ?? "").Trim().Length is >= 1 and <= 32
                && (avatar.Look ?? "").Length <= 255 && avatar.Gender is "M" or "F" && !(avatar.OnHorse && avatar.Kind == TemporaryAvatarKind.Bot))) {
            throw new PluginCallException(CallError.Invalid,
                "Each avatar needs the kind player or bot, a name of 1 to 32 characters, a look of at most 255 characters and the gender M or F. Only a player can ride a horse.");
        }

        if (Room(roomId) is not { Loaded: true } room) {
            throw new PluginCallException(CallError.NotFound, "The room is not loaded.");
        }

        var spot = tile ?? new Tile(0, 0);

        if (spot.X >= room.Width || spot.Y >= room.Length) {
            throw new PluginCallException(CallError.Invalid, "The tile is not part of the room.");
        }

        var added = avatars.Sum(avatar => avatar.OnHorse ? 2 : 1);
        var held = Held(room);

        if (held + added > MostTemporaryAvatarsPerRoom) {
            throw new PluginCallException(CallError.Invalid, $"This room has {held} temporary avatars and horses. A room holds at most {MostTemporaryAvatarsPerRoom}.");
        }

        if (_rooms.Sum(Held) + added > MostTemporaryAvatarsInHotel) {
            throw new PluginCallException(CallError.Invalid, $"The hotel holds at most {MostTemporaryAvatarsInHotel} temporary avatars and horses.");
        }

        var ids = new List<AvatarId>();

        foreach (var avatar in avatars) {
            var made = new FakeTemporaryAvatar(new(--_nextTemporaryId), avatar, spot);
            room.TemporaryAvatars.Add(made);
            ids.Add(made.Id);
        }

        return ids;
    }

    public async ValueTask<int> RemoveTemporaryAvatarsAsync(RoomId roomId, IReadOnlyList<AvatarId>? avatars = null)
    {
        await _hotel.CallAsync(null, false);

        if (avatars is { Count: < 1 or > MostTemporaryAvatarsPerRoom }) {
            throw new PluginCallException(CallError.Invalid, $"A list has 1 to {MostTemporaryAvatarsPerRoom} avatars.");
        }

        if (Room(roomId) is not { Loaded: true } room) {
            throw new PluginCallException(CallError.NotFound, "The room is not loaded.");
        }

        return room.TemporaryAvatars.RemoveAll(avatar => avatars == null || avatars.Contains(avatar.Id));
    }

    public async ValueTask<BatchResult> OrderTemporaryAvatarsAsync(RoomId roomId, IReadOnlyList<TemporaryAvatarOrder> orders)
    {
        await _hotel.CallAsync(null, false);

        if (orders.Count is < 1 or > MostFurniPerBatch) {
            throw new PluginCallException(CallError.Invalid, $"A batch has 1 to {MostFurniPerBatch} orders.");
        }

        if (!orders.All(order => (order.WalkTo is not { } to || IsTile(to)) && (order.Say ?? "").Length <= 100 && (order.WalkTo.HasValue || (order.Say ?? "").Length > 0))) {
            throw new PluginCallException(CallError.Invalid, $"Each order needs a tile from 0 to {HighestTileCoordinate}, a text of 1 to 100 characters, or both.");
        }

        if (Room(roomId) is not { Loaded: true } room) {
            throw new PluginCallException(CallError.NotFound, "The room is not loaded.");
        }

        var failures = new List<string>();

        for (var index = 0; index < orders.Count; index++) {
            var order = orders[index];

            if (room.TemporaryAvatars.FirstOrDefault(avatar => avatar.Id == order.Avatar) is not { } avatar) {
                failures.Add($"{index}: The avatar is not a temporary avatar of this plugin in this room.");
                continue;
            }

            if (order.WalkTo is { } walk) {
                if (walk.X >= room.Width || walk.Y >= room.Length) {
                    failures.Add($"{index}: The tile is not part of the room.");
                    continue;
                }

                avatar.Tile = walk;
            }

            if ((order.Say ?? "").Length > 0) {
                avatar.Said.Add(order.Say!);
            }
        }

        return new(orders.Count - failures.Count, failures);
    }

    private static int Held(FakeRoom room) => room.TemporaryAvatars.Sum(avatar => avatar.Avatar.OnHorse ? 2 : 1);

    public async ValueTask FireTriggerAsync<TTrigger>(RoomId roomId, AvatarId? avatar = null, FurniId? furniId = null, int key = 0) where TTrigger : IWiredTrigger
    {
        var name = _hotel.TriggerName(typeof(TTrigger))
                   ?? throw new InvalidOperationException($"{typeof(TTrigger).Name} is no Wired trigger of this plugin. A plugin fires only its own triggers.");
        await _hotel.CallAsync(null, false);

        if (roomId.Value <= 0 || Room(roomId) is not { Loaded: true } room
            || avatar is { } avatarId && avatarId.Value != 0 && room.Avatars.All(present => present.Id != avatarId)
            || furniId is { } furni && furni.Value != 0 && room.Furni.All(present => present.Id != furni)) {
            throw new PluginCallException(CallError.NotFound, "The room is not loaded, or the avatar or the furni is not in it.");
        }

        _fired.Add(new(roomId, name, avatar, furniId, key));
    }

    public async ValueTask<FurniDefinition?> FindAsync(int definitionId)
    {
        await _hotel.CallAsync(null, false);

        return definitionId <= 0 ? null : Definition(definitionId);
    }

    public async ValueTask<FurniDefinition?> FindAsync(string itemName)
    {
        await _hotel.CallAsync(null, false);

        if ((itemName ?? "").Length > LongestModelOrItemName) {
            throw new PluginCallException(CallError.Invalid, $"An item name has at most {LongestModelOrItemName} characters.");
        }

        return string.IsNullOrEmpty(itemName) ? null : _definitions.FirstOrDefault(definition => definition.ItemName == itemName);
    }

    /// <summary>
    /// Checks a batch like the emulator: the size, the values, the room and the player first. Then each furni on its own, so the answer
    /// names each furni that was not done by its place in the list, from 0.
    /// </summary>
    private async ValueTask<BatchResult> BatchAsync<T>(RoomId roomId, PlayerId playerId, IReadOnlyList<T> furni, string? badValues, Func<FakeRoom, FakePlayer, T, string?> run)
    {
        await _hotel.CallAsync(null, false);

        if (furni.Count is < 1 or > MostFurniPerBatch) {
            throw new PluginCallException(CallError.Invalid, $"A batch has 1 to {MostFurniPerBatch} furni.");
        }

        if (badValues != null) {
            throw new PluginCallException(CallError.Invalid, badValues);
        }

        if (roomId.Value <= 0 || playerId.Value <= 0) {
            throw new PluginCallException(CallError.NotFound, "The room or the player does not exist.");
        }

        if (Room(roomId) is not { Loaded: true } room) {
            throw new PluginCallException(CallError.NotFound, "The room is not loaded.");
        }

        if (_hotel.Known.FirstOrDefault(player => player.Id == playerId) is not { IsOnline: true } player) {
            throw new PluginCallException(CallError.NotFound, "The player is not online.");
        }

        if (player.RoomId != roomId) {
            throw new PluginCallException(CallError.Invalid, "The player is not in this room.");
        }

        var failures = new List<string>();

        for (var index = 0; index < furni.Count; index++) {
            if (run(room, player, furni[index]) is { } reason) {
                failures.Add($"{index}: {reason}");
            }
        }

        return new(furni.Count - failures.Count, failures);
    }

    internal FakeRoom? Room(RoomId id) => _rooms.FirstOrDefault(room => room.Info.Id == id);

    private FurniDefinition? Definition(int id) => _definitions.FirstOrDefault(definition => definition.Id == id);

    private FakePlayer Owner(PlayerId id) =>
        id.Value > 0 && _hotel.Known.FirstOrDefault(player => player.Id == id) is { } owner ? owner : throw new PluginCallException(CallError.NotFound, "The player does not exist.");

    private RoomId NextRoomId() => new(_rooms.Select(room => room.Info.Id.Value).DefaultIfEmpty(0).Max() + 1);

    private int NextFurniId() => _rooms.SelectMany(room => room.Furni).Select(furni => furni.Id.Value).DefaultIfEmpty(0).Max() + 1;

    private static bool HasRights(FakeRoom room, FakePlayer player) => room.Info.OwnerId == player.Id || room.Rights.Contains(player.Id);

    private static bool Fits(FakeRoom room, Tile tile) => tile.X < room.Width && tile.Y < room.Length;

    private static bool IsTile(Tile tile) => tile.X is >= 0 and <= HighestTileCoordinate && tile.Y is >= 0 and <= HighestTileCoordinate;

    private static bool IsRotation(int rotation) => rotation is >= 0 and <= 7;

    private static bool IsStateAndHeight(string? state, double? height) =>
        (state ?? "").Length <= LongestFurniState && (height is not { } given || double.IsFinite(given) && given is >= 0 and <= HighestFurniHeight);

    /// <summary>An empty state keeps the state of the furni. Any other state is a plain number. The fake does not know how many states a furni has.</summary>
    private static bool IsNumberState(string state) => state.Length == 0 || int.TryParse(state, NumberStyles.None, CultureInfo.InvariantCulture, out _);

    private static bool Turned(int rotation) => rotation % 4 == 2;

    /// <summary>The length rule of a room name. The hotel then filters the name and checks it again.</summary>
    private static void CheckRoomName(string name)
    {
        if (name.Trim().Length is < 3 or > 25 || name.Length > 25) {
            throw new PluginCallException(CallError.Invalid, "A room name has 3 to 25 characters.");
        }
    }
}
