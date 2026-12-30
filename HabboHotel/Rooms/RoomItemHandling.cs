using System.Collections.Concurrent;
using System.Drawing;
using Plus.HabboHotel.Items.DataFormat;
using Plus.Core;
using Plus.Core.Language;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Interactor;
using Plus.HabboHotel.Quests;

namespace Plus.HabboHotel.Rooms;

public partial class RoomItemHandling
{
    private readonly ConcurrentDictionary<uint, Item> _floorItems;
    private readonly Dictionary<uint, Item> _temporaryItems = new();
    private uint _nextTemporaryId = TemporaryItemIds.First;
    private uint _nextTemporaryWallId = TemporaryItemIds.First;

    /// <summary>
    /// The highest altitude a Wired copy is placed at: copies stacked "On top" stop at 35 per tile, the top one at z 35.0, with no error and no per-room cap.
    /// </summary>
    public const double TemporaryItemMaxAltitude = 35;

    private readonly ConcurrentDictionary<uint, Item> _movedItems;
    private readonly ConcurrentDictionary<uint, Item> _rollers;
    private readonly Room _room;
    private readonly IRoomItemStore _store;
    private readonly IRoomItemMetadataStore _metadata;
    private readonly IGameClientManager _clients;
    private readonly ILanguageManager _language;
    private readonly IItemInteractorFactory _interactors;
    private readonly IItemTravelStore _travelStore;
    private readonly IRewardTrackManager _rewards;
    private readonly ConcurrentDictionary<uint, Item> _wallItems;
    private int _mRollerCycle;
    private readonly ConcurrentDictionary<uint, RoomItemSave> _restorePoint = new();
    private volatile bool _restoreOnDispose;
    private int _mRollerSpeed;
    private readonly ConcurrentDictionary<uint, byte> _movedByUser = new();

    private ConcurrentQueue<Item> _roomItemUpdateQueue;

    public int HopperCount;

    public RoomItemHandling(Room room, IRoomItemStore store, IRoomItemMetadataStore metadata,
        IGameClientManager clients, ILanguageManager language, IItemInteractorFactory interactors, IItemTravelStore travelStore,
        IRewardTrackManager rewards)
    {
        _room = room;
        _store = store;
        _metadata = metadata;
        _clients = clients;
        _language = language;
        _interactors = interactors;
        _travelStore = travelStore;
        _rewards = rewards;
        HopperCount = 0;
        GotRollers = false;
        // A room without a speed controller steps its rollers every 2000 ms, which is 4 room ticks.
        _mRollerSpeed = 3;
        _mRollerCycle = 0;
        _movedItems = new();
        _rollers = new();
        _wallItems = new();
        _floorItems = new();
        _roomItemUpdateQueue = new();
    }

    public bool GotRollers { get; set; }

    public ICollection<Item> GetFloor => _floorItems.Values;

    /// <summary>Searches the live floor items without copying them all first, so a match returns early.</summary>
    public Item? FindFloor(Func<Item, bool> match)
    {
        foreach (var (_, item) in _floorItems) {
            if (match(item)) {
                return item;
            }
        }

        return null;
    }

    internal Item? FindNearestFloor(Point position, Func<Item, bool> matches)
    {
        Item? nearest = null;
        var distance = int.MaxValue;

        foreach (var (_, item) in _floorItems) {
            var nextDistance = Math.Abs(item.GetX - position.X) + Math.Abs(item.GetY - position.Y);

            if (nextDistance < distance && matches(item)) {
                nearest = item;
                distance = nextDistance;
            }
        }

        return nearest;
    }

    public ICollection<Item> GetWall => _wallItems.Values;

    public IEnumerable<Item> GetWallAndFloor => _floorItems.Values.Concat(_wallItems.Values);

    public void TryAddRoller(uint itemId, Item roller)
    {
        _rollers.TryAdd(itemId, roller);
    }

    public void QueueRoomItemUpdate(Item item)
    {
        _roomItemUpdateQueue.Enqueue(item);
    }

    /// <summary>The number of room ticks (500 ms each) between two roller steps.</summary>
    public int RollerStepTicks => ConfigurationItemStates.RollerSpeedController(_room) != null
        ? ConfigurationItemStates.RollerStepMilliseconds(_room) / 500
        : _mRollerSpeed + 1;

    public void SetSpeed(int p)
    {
        _mRollerSpeed = p;
    }

    public string? WallPositionCheck(string wallPosition) => WallPosition.NormalizePlacement(wallPosition);

    // Accepts the id the client knows a furni by (a Builders Club furni's band id) as well as the stored id.
    public Item? GetItem(uint pId)
    {
        pId = BuildersClubItemIds.FromWire(pId);

        if (_floorItems != null && _floorItems.ContainsKey(pId)) {
            Item? item = null;

            if (_floorItems.TryGetValue(pId, out item)) {
                return item;
            }
        }
        else if (_wallItems != null && _wallItems.ContainsKey(pId)) {
            Item? item = null;

            if (_wallItems.TryGetValue(pId, out item)) {
                return item;
            }
        }

        return null;
    }

    private void CycleRollers()
    {
        var controller = ConfigurationItemStates.RollerSpeedController(_room);

        if (_rollers.IsEmpty && controller == null) {
            return;
        }

        var speed = RollerStepTicks - 1;

        if (_mRollerCycle < speed) {
            _mRollerCycle++;

            return;
        }

        if (!_rollers.IsEmpty) {
            _room.GetGameMap().Navigation.Executor.Rollers.Run(_rollers.Values.ToList());
        }

        _mRollerCycle = 0;

        if (controller != null) {
            InteractorRollerSpeed.AnimateStep(_room, controller);
        }
    }

    public void RemoveItem(Item item)
    {
        if (item == null) {
            return;
        }

        lock (_payloadGate) {
            _movedItems.TryRemove(new KeyValuePair<uint, Item>(item.Id, item));
        }

        lock (_playingBalls) {
            _playingBalls.Remove(item);
        }

        _rollers.TryRemove(new KeyValuePair<uint, Item>(item.Id, item));
    }

    // Rollers run after the avatars step in the room tick.
    public void OnRollerCycle()
    {
        var waited = _movedByUser.Keys.ToArray();

        if (GotRollers || !_rollers.IsEmpty || ConfigurationItemStates.RollerSpeedController(_room) != null) {
            try {
                CycleRollers();
            }
            catch //(Exception e)
            {
                // Logging.LogThreadException(e.ToString(), "rollers for room with ID " + room.RoomId);
                GotRollers = false;
            }
        }

        foreach (var id in waited) {
            _movedByUser.TryRemove(id, out _);
        }
    }

    // Furni a user places or moves onto a tile, or Wired moves to another tile, waits one room tick before a roller takes it.
    // A roller moved that way waits one room tick before it carries its load.
    internal bool WaitsForRoller(Item item) => _movedByUser.ContainsKey(item.Id);

    internal void WaitForRoller(Item item) => _movedByUser[item.Id] = 0;

    private readonly Dictionary<Item, long> _playingBalls = [];
    private long _itemTick;

    internal void PlayPetBall(Item ball)
    {
        lock (_playingBalls) {
            if (!ReferenceEquals(GetItem(ball.Id), ball)) {
                return;
            }

            _playingBalls[ball] = _itemTick + (int)(TimeSpan.FromSeconds(3.5) / RoomCycle.Interval);
            SetPetBallState(ball, "1");
        }
    }

    private static void SetPetBallState(Item ball, string state)
    {
        if (ball.ExtraData is not LegacyDataFormat) {
            ball.ExtraData = new LegacyDataFormat();
        }

        ball.LegacyDataString = state;
        ball.UpdateUsedState();
    }

    public void OnCycle()
    {
        lock (_playingBalls) {
            _itemTick++;

            foreach (var (ball, stopAt) in _playingBalls) {
                if (_itemTick >= stopAt) {
                    _playingBalls.Remove(ball);

                    if (ReferenceEquals(GetItem(ball.Id), ball)) {
                        SetPetBallState(ball, "0");
                    }
                }
            }
        }

        if (_roomItemUpdateQueue.Count > 0) {
            var addItems = new List<Item>();

            while (_roomItemUpdateQueue.Count > 0) {
                var item = (Item)null;

                if (_roomItemUpdateQueue.TryDequeue(out item)) {
                    item.ProcessUpdates();

                    if (item.UpdateCounter > 0) {
                        addItems.Add(item);
                    }
                }
            }

            foreach (var item in addItems.ToList()) {
                if (item == null) {
                    continue;
                }

                _roomItemUpdateQueue.Enqueue(item);
            }
        }
    }

    public ICollection<Item> GetRollers() => _rollers.Values;

    public void Dispose()
    {
        SaveFurniture();

        if (_restoreOnDispose) {
            try {
                _store.Restore(_restorePoint.Values.ToArray());
            }
            catch (Exception e) {
                ExceptionLogger.LogCriticalException(e);
            }
        }

        foreach (var item in GetWallAndFloor.ToList()) {
            if (item == null) {
                continue;
            }

            if (item.IsFloorItem || item.IsTemporary) {
                _room.GetWired()?.DetachRoomItem(item);
            }

            item.Destroy();
        }

        _movedItems.Clear();
        _rollers.Clear();
        _wallItems.Clear();
        _floorItems.Clear();
        _temporaryItems.Clear();
        _roomItemUpdateQueue = null;
    }
}

internal readonly record struct FloorMove(Item Item, int X, int Y, double Z);
