using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using System.Collections.Concurrent;
using System.Drawing;
using Microsoft.Extensions.Logging;
using Plus.Core.Settings;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms.PathFinding;
using Plus.HabboHotel.Quests;

namespace Plus.HabboHotel.Rooms;

public partial class Gamemap
{
    private ConcurrentDictionary<Point, List<uint>> _coordinatedItems;
    private double[,] _itemHeightMap;
    // Map mutations and snapshot capture share a lock; delivery never holds it.
    private readonly object _placementLock = new();
    private readonly Dictionary<Point, short> _placementMap = new();
    private readonly HashSet<Point> _placementDirty = new();
    internal object PlacementSync => _placementLock;
    private readonly Queue<PlacementDelivery> _placementOutbound = new();
    private long _placementVersion;
    private long _placementDeliveredVersion;
    private bool _placementSending;
    private bool _placementClosed;
    private readonly Room _placementRoom;
    // Arrays belong exclusively to the queued snapshot and are never changed after capture.
    private sealed record PlacementRecipient(GameClient Session, RoomUser Visit);
    private sealed record PlacementDelivery(long Version, short[,] Heights,
        HeightMapUpdateComposer.Tile[]? Changes, RoomUser[] Visits, GameClient? EntrySession = null)
    {
        public bool Entry => EntrySession != null;
    }
    private short[,]? _placementSnapshot;
    private int _placementWidth;
    private int _placementHeight;

    internal readonly record struct PlacementTile(double PlacementZ, bool CanStack, bool HasHelper);

    private Room _room;
    private readonly ISettingsManager _settings;
    private byte[,] _structuralMap;
    private Point[] _roamTargets;
    private ConcurrentDictionary<Point, List<RoomUser>> _userMap;

    public Gamemap(Room room, RoomModel model, ILogger<RoomNavigation> navigationLogger,
        ISettingsManager settings, IGroupManager groups, IDatabase database, IRewardTrackManager rewards)
    {
        _room = room;
        _settings = settings;
        _placementRoom = room;
        StaticModel = model;
        var pathfindingSettings = PathfindingSettings.Load(settings);
        Navigation = new(room, model, pathfindingSettings, navigationLogger, groups, database, rewards);
        Gates = new(room, () => Navigation.GateOccupancy);
        DiagonalEnabled = true;
        Model = new(StaticModel);
        _placementWidth = Model.MapSizeX;
        _placementHeight = Model.MapSizeY;
        _coordinatedItems = new();
        _itemHeightMap = new double[Model.MapSizeX, Model.MapSizeY];
        _userMap = new();
        // Floor that stays valid while RoomUserManager zeroes live tiles under standing users.
        GameMap = new byte[Model.MapSizeX, Model.MapSizeY];
        FillFloorStates(GameMap);
        _structuralMap = (byte[,])GameMap.Clone();
    }

    public RoomNavigation Navigation { get; }

    public GateTransitionService Gates { get; }

    public bool DiagonalEnabled { get; set; }

    public DynamicRoomModel Model { get; private set; }

    public RoomModel StaticModel { get; private set; }

    public byte[,] EffectMap { get; private set; }

    public byte[,] GameMap { get; private set; }

    public void AddUserToMap(RoomUser user, Point coord)
    {
        if (user.Movement.RegisteredMapCoordinate is { } previous) {
            RemoveUserFromMap(user, previous);
        }

        user.Movement.RegisteredMapCoordinate = coord;

        if (_userMap.ContainsKey(coord)) {
            _userMap[coord].Add(user);
        }
        else {
            var users = new List<RoomUser>
            {
                user
            };
            _userMap.TryAdd(coord, users);
        }
    }

    public void TeleportToItem(RoomUser user, Item item)
    {
        if (item == null || user == null) {
            return;
        }

        Navigation.ForcePlace(user, item.GetX, item.GetY, item.GetZ, ForceResolution.ExactZ);
    }

    public void UpdateUserMovement(Point oldCoord, Point newCoord, RoomUser user)
    {
        RemoveUserFromMap(user, oldCoord);
        AddUserToMap(user, newCoord);
    }

    public void RemoveUserFromMap(RoomUser user, Point coord)
    {
        coord = user.Movement.RegisteredMapCoordinate ?? coord;
        user.Movement.RegisteredMapCoordinate = null;

        if (_userMap.TryGetValue(coord, out var registered)) {
            registered.RemoveAll(other => ReferenceEquals(other, user));
        }
    }

    public bool MapGotUser(Point coord) => GetRoomUsers(coord).Count > 0;

    public List<RoomUser> GetRoomUsers(Point coord)
    {
        if (_userMap.ContainsKey(coord)) {
            return _userMap[coord];
        }

        return new();
    }

    public bool TryGetRandomWalkableSquare(out Point square) => TryGetRandomWalkableSquare(false, out square);

    public bool TryGetRandomWalkableSquare(bool ignoreOccupancy, out Point square)
    {
        var targets = ignoreOccupancy ? RoamTargets() : LiveOpenTiles();

        if (targets.Length == 0) {
            square = default;

            return false;
        }

        square = targets[Random.Shared.Next(targets.Length)];

        return true;
    }

    public Point GetRandomWalkableSquare()
    {
        if (TryGetRandomWalkableSquare(out var square)) {
            return square;
        }

        // Invalid-door repair still expects a point when the model has no floor.
        return new(0, 0);
    }

    internal Point[] WalkableSquares() => RoamTargets();

    private Point[] LiveOpenTiles()
    {
        if (GameMap == null || Model == null) {
            return Array.Empty<Point>();
        }

        var width = GameMap.GetLength(0);
        var height = GameMap.GetLength(1);
        var targets = new List<Point>();

        for (var y = 0; y < height; y++) {
            for (var x = 0; x < width; x++) {
                if (x == Model.DoorX && y == Model.DoorY) {
                    continue;
                }

                if (GameMap[x, y] == 1) {
                    targets.Add(new(x, y));
                }
            }
        }

        return targets.ToArray();
    }

    private Point[] RoamTargets()
    {
        var cached = _roamTargets;

        if (cached != null) {
            return cached;
        }

        var map = _structuralMap ?? GameMap;

        if (map == null || Model == null) {
            return _roamTargets = Array.Empty<Point>();
        }

        var width = map.GetLength(0);
        var height = map.GetLength(1);
        var targets = new List<Point>();

        for (var y = 0; y < height; y++) {
            for (var x = 0; x < width; x++) {
                if (x == Model.DoorX && y == Model.DoorY) {
                    continue;
                }

                // Freeroam historically picked open floor only, not seats or beds.
                if (map[x, y] == 1) {
                    targets.Add(new(x, y));
                }
            }
        }

        return _roamTargets = targets.ToArray();
    }

    private void FillFloorStates(byte[,] map)
    {
        var width = map.GetLength(0);
        var height = map.GetLength(1);

        for (var y = 0; y < height; y++) {
            for (var x = 0; x < width; x++) {
                if (x == Model.DoorX && y == Model.DoorY) {
                    map[x, y] = 3;
                }
                else if (Model.SqState != null && x < Model.SqState.GetLength(0) && y < Model.SqState.GetLength(1) && Model.SqState[x, y] == SquareState.Open) {
                    map[x, y] = 1;
                }
                else if (Model.SqState != null && x < Model.SqState.GetLength(0) && y < Model.SqState.GetLength(1) && Model.SqState[x, y] == SquareState.Seat) {
                    map[x, y] = 2;
                }
                else {
                    map[x, y] = 0;
                }
            }
        }
    }

    private void CopyStructural()
    {
        if (GameMap == null) {
            return;
        }

        _structuralMap = (byte[,])GameMap.Clone();
        _roamTargets = null;
    }

    private void WriteStructural(int x, int y, byte state)
    {
        var map = _structuralMap;

        if (map == null || (uint)x >= (uint)map.GetLength(0) || (uint)y >= (uint)map.GetLength(1)) {
            return;
        }

        if (map[x, y] == state) {
            return;
        }

        map[x, y] = state;
        _roamTargets = null;
    }

    // V2 only: the walkability ConstructMapForItem writes when an item is the top of its cell
    // (1 walkable or an open gate, 3 seat/bed/small tent, otherwise 0). Mirrors that legacy rule.
    internal byte ItemWalkState(Item item)
    {
        if (item.Definition.Walkable) {
            return 1;
        }

        if (item.Definition.InteractionType == InteractionType.Gate && item.LegacyDataString == "1") {
            return 1;
        }

        return item.Definition.IsSeat || item.Definition.InteractionType is InteractionType.Bed or InteractionType.TentSmall
            ? (byte)3 : (byte)0;
    }

    private byte StructuralTile(int x, int y)
    {
        var map = _structuralMap ?? GameMap;

        if (map == null || (uint)x >= (uint)map.GetLength(0) || (uint)y >= (uint)map.GetLength(1)) {
            return 0;
        }

        return map[x, y];
    }

    public bool IsInMap(int x, int y)
    {
        var walkableSquares = new List<Point>();

        for (var dY = 0; dY < GameMap.GetUpperBound(1); dY++) {
            for (var dX = 0; dX < GameMap.GetUpperBound(0); dX++) {
                if (StaticModel.DoorX != dX && StaticModel.DoorY != dY && GameMap[dX, dY] == 1) {
                    walkableSquares.Add(new(dX, dY));
                }
            }
        }

        if (walkableSquares.Contains(new(x, y))) {
            return true;
        }

        return false;
    }

    public void Dispose()
    {
        lock (_placementLock) {
            if (Model == null) {
                return;
            }

            ClosePlacementUpdates();
            _userMap.Clear();
            Model.Destroy();
            _coordinatedItems.Clear();
            Array.Clear(GameMap, 0, GameMap.Length);
            Array.Clear(EffectMap, 0, EffectMap.Length);
            Array.Clear(_itemHeightMap, 0, _itemHeightMap.Length);
            _userMap = null;
            _structuralMap = null;
            _roamTargets = null;
            GameMap = null;
            EffectMap = null;
            _itemHeightMap = null;
            _coordinatedItems = null;
            Model = null;
            _room = null;
            StaticModel = null;
        }
    }
}
