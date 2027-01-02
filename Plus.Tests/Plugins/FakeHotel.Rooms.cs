using System.Collections.Concurrent;
using Plus.Plugin.Protocol;
using Plus.Plugins;

namespace Plus.Tests.Plugins;

// The rooms of the fake hotel. Room 15 belongs to Frank and is loaded. A player is in a room when the list of online players says so.
internal sealed partial class FakeHotel
{
    public const int ChairDefinition = 120;

    public ConcurrentDictionary<int, RoomRow> Rooms { get; } = new() { [15] = new(15, "Lobby", 42, "Frank") };

    /// <summary>The furni in loaded rooms, by id.</summary>
    public ConcurrentDictionary<int, FurniSnapshot> RoomFurni { get; } = new()
    {
        [501] = Chair(501, 0, 0, "0"),
        [502] = Chair(502, 1, 0, "1"),
    };

    /// <summary>How many more furni the snapshot of room 15 shows, to make it large.</summary>
    public int ExtraSnapshotFurni { get; set; }

    /// <summary>What the room calls did, one line each, in order.</summary>
    public ConcurrentQueue<string> RoomWork { get; } = new();

    public bool? LastCopyKeptValuables { get; private set; }

    private int _nextRoom = 100;

    public static FurniSnapshot Chair(int id, int x, int y, string state) => new(id, ChairDefinition, "chair_basic", "default", x, y, 1, 1, 0, 2, state, 42);

    public Task<RoomRow?> FindRoomAsync(int roomId) => Task.FromResult<RoomRow?>(Rooms.TryGetValue(roomId, out var room) ? room : null);

    /// <summary>The loaded rooms that hang, so no call comes through.</summary>
    public HashSet<int> BusyRooms { get; } = [];

    public Task<RoomSnapshotRow?> SnapshotRoomAsync(int roomId)
    {
        if (BusyRooms.Contains(roomId)) {
            throw new Plus.HabboHotel.Rooms.RoomBusyException((uint)roomId);
        }

        if (!LoadedRooms.Contains(roomId) || !Rooms.TryGetValue(roomId, out var room)) {
            return Task.FromResult<RoomSnapshotRow?>(null);
        }

        TileRow[] tiles = [new(0, 0, 0, true), new(1, 0, 0.5, false), new(0, 1, 0, true), new(1, 1, 1, true)];
        var furni = RoomFurni.Values.OrderBy(item => item.Id).Concat(Enumerable.Range(10_000, ExtraSnapshotFurni).Select(id => Chair(id, 1, 1, "0"))).ToArray();
        WiredAvatar[] avatars = [new(1, 42, "Frank", 0, 1, 0, 0, 1, 0, 0, false)];

        return Task.FromResult<RoomSnapshotRow?>(new(room, 2, 2, tiles, avatars, furni, true, [new(1, 7, [1]), new(2, 0, [])]));
    }

    /// <summary>Not found for a room that is not loaded or a player who is not online. A player in another room is refused.</summary>
    private CallOutcome? Refused(int roomId, int playerId)
    {
        if (!LoadedRooms.Contains(roomId)) {
            return CallStatus.NotFound;
        }

        lock (Online) {
            if (Online.FirstOrDefault(player => player.Id == playerId) is not { Id: > 0 } player) {
                return new CallOutcome(CallStatus.NotFound, "The player is not online.");
            }

            return player.RoomId == roomId ? null : new CallOutcome(CallStatus.Invalid, "The player is not in this room.");
        }
    }

    public Task<(CallOutcome Outcome, BatchAnswer Answer)> PlaceFurniAsync(FurniPlaceBatch batch) => Batch(batch.RoomId, batch.PlayerId, batch.Furni, furni =>
    {
        if (Inventory.GetValueOrDefault((batch.PlayerId, furni.DefinitionId)) <= 0) {
            return "The player has no furni with this definition in the inventory.";
        }

        Inventory[(batch.PlayerId, furni.DefinitionId)]--;
        RoomWork.Enqueue($"place {furni.DefinitionId} at {furni.X},{furni.Y} rot {furni.Rotation} state '{furni.State}' height {(furni.HasHeight ? furni.Height.ToString(System.Globalization.CultureInfo.InvariantCulture) : "stack")}");

        return null;
    });

    public Task<(CallOutcome Outcome, BatchAnswer Answer)> MoveFurniAsync(FurniMoveBatch batch) => Batch(batch.RoomId, batch.PlayerId, batch.Furni, furni =>
    {
        if (!RoomFurni.TryGetValue(furni.FurniId, out var placed)) {
            return "The furni is not in this room.";
        }

        RoomFurni[furni.FurniId] = placed with
        {
            X = furni.X,
            Y = furni.Y,
            Rotation = furni.Rotation,
            Height = furni.HasHeight ? furni.Height : placed.Height,
            State = furni.State.Length > 0 ? furni.State : placed.State,
        };
        RoomWork.Enqueue($"move {furni.FurniId} to {furni.X},{furni.Y} rot {furni.Rotation} state '{furni.State}' height {(furni.HasHeight ? furni.Height.ToString(System.Globalization.CultureInfo.InvariantCulture) : "stack")}");

        return null;
    });

    public Task<(CallOutcome Outcome, BatchAnswer Answer)> PickUpFurniAsync(FurniPickUpBatch batch) => Batch(batch.RoomId, batch.PlayerId, batch.FurniIds, id =>
    {
        if (!RoomFurni.TryRemove(id, out _)) {
            return "The furni is not in this room.";
        }

        RoomWork.Enqueue($"pick {id}");

        return null;
    });

    private Task<(CallOutcome Outcome, BatchAnswer Answer)> Batch<T>(int roomId, int playerId, IReadOnlyList<T> items, Func<T, string?> run)
    {
        if (Refused(roomId, playerId) is { } refused) {
            return Task.FromResult<(CallOutcome, BatchAnswer)>((refused, default));
        }

        var failures = new List<BatchFailure>();

        for (var i = 0; i < items.Count; i++) {
            if (run(items[i]) is { } reason) {
                failures.Add(new(i, reason));
            }
        }

        return Task.FromResult<(CallOutcome, BatchAnswer)>((CallStatus.Ok, new(items.Count - failures.Count, [.. failures])));
    }

    public Task<(CallOutcome Outcome, int RoomId)> CreateRoomAsync(RoomCreation creation)
    {
        if (!Exists(creation.OwnerId)) {
            return Task.FromResult<(CallOutcome, int)>((CallStatus.NotFound, 0));
        }

        if (creation.Model != "model_a") {
            return Task.FromResult<(CallOutcome, int)>((new CallOutcome(CallStatus.Invalid, "The hotel has no room model with this name."), 0));
        }

        var id = Interlocked.Increment(ref _nextRoom);
        Rooms[id] = new(id, creation.Name, creation.OwnerId, $"player{creation.OwnerId}");
        RoomWork.Enqueue($"create {id} '{creation.Name}' {creation.Model} for {creation.OwnerId}");

        return Task.FromResult<(CallOutcome, int)>((CallStatus.Ok, id));
    }

    public Task<(CallOutcome Outcome, RoomCopyAnswer Answer)> CopyRoomAsync(RoomCopyRequest request, bool keepValuables)
    {
        if (!Rooms.ContainsKey(request.RoomId) || !Exists(request.NewOwnerId)) {
            return Task.FromResult<(CallOutcome, RoomCopyAnswer)>((CallStatus.NotFound, default));
        }

        LastCopyKeptValuables = keepValuables;
        var id = Interlocked.Increment(ref _nextRoom);
        Rooms[id] = new(id, request.Name, request.NewOwnerId, $"player{request.NewOwnerId}");
        RoomWork.Enqueue($"copy {request.RoomId} to {id} '{request.Name}' for {request.NewOwnerId}{(request.WithFurni ? " with furni" : "")}");

        return Task.FromResult<(CallOutcome, RoomCopyAnswer)>((CallStatus.Ok, request.WithFurni ? new(id, 3, keepValuables ? 0 : 2) : new(id, 0, 0)));
    }

    public Task<CallOutcome> SetRoomOwnerAsync(RoomOwnerChange change)
    {
        if (!Rooms.TryGetValue(change.RoomId, out var room) || !Exists(change.NewOwnerId)) {
            return Task.FromResult<CallOutcome>(CallStatus.NotFound);
        }

        Rooms[change.RoomId] = room with { OwnerId = change.NewOwnerId };
        RoomWork.Enqueue($"owner {change.RoomId} {change.NewOwnerId}");

        return Task.FromResult<CallOutcome>(CallStatus.Ok);
    }

    public Task<CallOutcome> SendPlayerAsync(PlayerSend send)
    {
        bool online;

        lock (Online) {
            online = Online.Any(player => player.Id == send.PlayerId);
        }

        if (!online || !Rooms.ContainsKey(send.RoomId)) {
            return Task.FromResult<CallOutcome>(CallStatus.NotFound);
        }

        RoomWork.Enqueue($"send {send.PlayerId} to {send.RoomId}");

        return Task.FromResult<CallOutcome>(CallStatus.Ok);
    }

    private static readonly FurniDefinitionSnapshot ChairRow = new(ChairDefinition, "chair_basic", "Chair", 0, 1234, "default", 1, 2, 1.5, true, false, true);

    public Task<FurniDefinitionSnapshot?> FurniDefinitionAsync(int id, string itemName) =>
        Task.FromResult<FurniDefinitionSnapshot?>(id == ChairDefinition || id == 0 && itemName == "chair_basic" ? ChairRow : null);

    /// <summary>The temporary avatars of each plugin, by id.</summary>
    public ConcurrentDictionary<int, string> TemporaryAvatars { get; } = new();

    private int _nextAvatar = 1000;

    public Task<(CallOutcome Outcome, int[] Ids)> AddTemporaryAvatarsAsync(string pluginId, TemporaryAvatarAdd add)
    {
        if (!LoadedRooms.Contains(add.RoomId)) {
            return Task.FromResult<(CallOutcome, int[])>((CallStatus.NotFound, []));
        }

        var ids = add.Avatars.Select(_ => Interlocked.Increment(ref _nextAvatar)).ToArray();

        foreach (var (id, avatar) in ids.Zip(add.Avatars)) {
            TemporaryAvatars[id] = pluginId;
            RoomWork.Enqueue($"avatar {id} {avatar.Kind} {avatar.Name} '{avatar.Look}' {avatar.Gender}{(avatar.OnHorse ? " horse" : "")}{(add.HasTile ? $" at {add.X},{add.Y} rot {add.Rotation}" : "")}");
        }

        return Task.FromResult<(CallOutcome, int[])>((CallStatus.Ok, ids));
    }

    public Task<(CallOutcome Outcome, int Count)> RemoveTemporaryAvatarsAsync(string pluginId, int roomId, int[] ids)
    {
        var gone = TemporaryAvatars.Where(pair => pair.Value == pluginId && (ids.Length == 0 || ids.Contains(pair.Key))).Select(pair => pair.Key).ToList();
        gone.ForEach(id => TemporaryAvatars.TryRemove(id, out _));

        return Task.FromResult<(CallOutcome, int)>((CallStatus.Ok, gone.Count));
    }

    public Task<(CallOutcome Outcome, BatchAnswer Answer)> OrderTemporaryAvatarsAsync(string pluginId, TemporaryAvatarOrderBatch batch)
    {
        var failures = new List<BatchFailure>();

        for (var i = 0; i < batch.Orders.Length; i++) {
            var order = batch.Orders[i];

            if (TemporaryAvatars.GetValueOrDefault(order.Avatar) != pluginId) {
                failures.Add(new(i, "The avatar is not a temporary avatar of this plugin in this room."));
                continue;
            }

            RoomWork.Enqueue($"order {order.Avatar}{(order.HasTile ? $" to {order.X},{order.Y}" : "")}{(order.Say.Length > 0 ? $" say {order.Say}" : "")}");
        }

        return Task.FromResult<(CallOutcome, BatchAnswer)>((CallStatus.Ok, new(batch.Orders.Length - failures.Count, [.. failures])));
    }

    public Task RemoveAllTemporaryAvatarsAsync(string pluginId)
    {
        RoomWork.Enqueue($"remove all avatars of {pluginId}");

        return RemoveTemporaryAvatarsAsync(pluginId, 0, []);
    }
}
