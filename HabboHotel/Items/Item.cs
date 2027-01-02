using System.Collections.Frozen;
using System.Drawing;
using Plus.HabboHotel.Items.DataFormat;
using Plus.HabboHotel.Items.Interactor;
using Plus.HabboHotel.Items.Rentals;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.RentableSpaces;
using Plus.HabboHotel.Rooms.Games.Freeze;
using Plus.HabboHotel.Rooms.Games.Teams;
using Plus.HabboHotel.Rooms.PathFinding;
using Plus.HabboHotel.Users.Inventory.Furniture;

namespace Plus.HabboHotel.Items;

public partial class Item
{
    private object? _navSync;
    internal object NavSync => LazyInitializer.EnsureInitialized(ref _navSync);
    internal bool HasNavigationLock => _navSync != null;
    // Enabled before room admission; attachment may follow or be removed later.
    // PlacementSync may nest NavSync. NavSync never nests PlacementSync or callbacks.
    private bool _navigationSynchronized;
    internal void EnableNavigationSynchronization() => Volatile.Write(ref _navigationSynchronized, true);
    private NavInputs? _navigationInputs;
    internal NavInputs? NavigationInputs
    {
        get => Volatile.Read(ref _navigationInputs);
        set => Volatile.Write(ref _navigationInputs, value);
    }

    private void PublishIfAttached(bool stateOnly = false)
    {
        if (!Volatile.Read(ref _navigationSynchronized)) {
            return;
        }

        lock (NavSync) {
            if (NavigationInputs is { } inputs && (!stateOnly || NavItemRecord.StateRelevant(Definition))) {
                inputs.PublishCurrent(this);
            }
        }
    }
    internal int NavMutationDepth;
    private long _stateGeneration;
    // Bumped when the stored state value changes and by every UpdateState; lets queued approach intents notice state changes that never reach a nav record.
    internal long StateGeneration => Volatile.Read(ref _stateGeneration);
    internal int DirectMoves;
    private long _placement;
    internal long Placement => Volatile.Read(ref _placement);
    internal void AdvancePlacement() => Interlocked.Increment(ref _placement);

    public uint Id
    {
        get;
        set
        {
            field = value;
            MarkWiredMovement();
        }
    }
    public bool IsTemporary { get; internal init; }
    /// <summary>True while a room move (not a new placement) runs the interactor's placement hook.</summary>
    internal bool Moving { get; set; }
    // Placed from the Builders Club catalogue: it counts against the placer's Builders Club furni limit and is deleted,
    // never stored, when it leaves the room.
    public bool IsBuildersClub { get; init; }
    /// <summary>Set while the furni is rented from the shop.</summary>
    public FurniRental? Rental { get; set; }
    /// <summary>The running rent of a rentable space.</summary>
    public RentableSpaceRent? SpaceRent { get; set; }
    /// <summary>The rented space that the renter put this furni in, or 0.</summary>
    public uint RentedSpaceId { get; set; }
    /// <summary>A Builders Club teleport and a copy that Wired places have no partner. Using one only switches its state.</summary>
    public bool IsLinkedTeleport => Definition.InteractionType == InteractionType.Teleport && !IsBuildersClub && !IsTemporary;
    public uint OwnerId { get; set; }
    public uint RoomId { get; set; }
    public ItemDefinition Definition { get; set; }
    private IFurniObjectData _extraData = FurniObjectData.Empty;
    public IFurniObjectData ExtraData
    {
        get => _extraData;
        set
        {
            if (!Volatile.Read(ref _navigationSynchronized)) {
                StoreExtraData(value);

                return;
            }

            lock (NavSync) {
                StoreExtraData(value);

                if (NavigationInputs is { } inputs && NavItemRecord.StateRelevant(Definition)) {
                    inputs.PublishCurrent(this);
                }
            }
        }
    }
    /// <summary>Seconds a native game timer restarts and resets to. 0 until the timer is attached.</summary>
    public int TimerDurationSeconds { get; set; }
    public uint UniqueNumber { get; set; }
    public uint UniqueSeries { get; set; }
    public string WallCoordinates = string.Empty;

    public string LegacyDataString
    {
        get
        {
            if (ExtraData is LegacyDataFormat data) {
                return data.Data;
            }

            return string.Empty;
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        set
        {
            if (!Volatile.Read(ref _navigationSynchronized)) {
                if (_extraData is LegacyDataFormat data) {
                    var before = data.Data;
                    var changed = before != value;
                    data.Data = value;

                    if (changed) {
                        MarkInteractionStateChanged();
                        NoteStateWrite();
                    }
                }

                return;
            }

            SetNavigationState(value);
        }
    }



    private void SetNavigationState(string value)
    {
        LegacyDataFormat? changed = null;

        lock (NavSync) {
            if (_extraData is LegacyDataFormat data) {
                var before = data.Data;
                var different = before != value;
                data.StoreWithoutNotification(value);

                if (different) {
                    MarkInteractionStateChanged();
                    NoteStateWrite();
                }

                changed = data;
            }

            if (NavigationInputs is { } inputs && NavItemRecord.StateRelevant(Definition)) {
                inputs.PublishCurrent(this);
            }
        }

        changed?.NotifyDataUpdated();
    }

    // v2 gate sequencer: the same write, but the notification is left to the caller (after its locks are released).
    internal LegacyDataFormat? StoreStateQuietly(string value)
    {
        if (!Volatile.Read(ref _navigationSynchronized)) {
            if (_extraData is not LegacyDataFormat plain) {
                return null;
            }

            var before = plain.Data;
            var different = before != value;
            plain.StoreWithoutNotification(value);

            if (different) {
                MarkInteractionStateChanged();
                NoteStateWrite();
            }

            return plain;
        }

        LegacyDataFormat? changed = null;

        lock (NavSync) {
            if (_extraData is LegacyDataFormat data) {
                var before = data.Data;
                var different = before != value;
                data.StoreWithoutNotification(value);

                if (different) {
                    MarkInteractionStateChanged();
                    NoteStateWrite();
                }

                changed = data;
            }

            if (NavigationInputs is { } inputs && NavItemRecord.StateRelevant(Definition)) {
                inputs.PublishCurrent(this);
            }
        }

        return changed;
    }

    private void StoreExtraData(IFurniObjectData value)
    {
        var replaced = !ReferenceEquals(_extraData, value);
        var previous = _extraData;
        _extraData = value;

        if (!replaced) {
            return;
        }

        MarkInteractionStateChanged();

        // Only a legacy state replaced by another legacy state is a state change; format swaps are not.
        if (previous is LegacyDataFormat before && value is LegacyDataFormat after
            && !string.Equals(before.Data, after.Data, StringComparison.Ordinal)) {
            NoteStateWrite();
        }
    }

    // Store first, then bump: a click that captured the old generation can only be invalidated, never wrongly kept.
    private void MarkInteractionStateChanged() => Interlocked.Increment(ref _stateGeneration);

    // Every actual legacy state write, for Wired to report once. Callers may hold NavSync: this only enqueues.
    private void NoteStateWrite()
    {
        if (_room is { } room) {
            FurnitureStateEvents.Record(room, this);
        }
    }

    /// TODO @80O: Cleanup shit below
    private Room? _room;
    private TimeProvider? _interactionClock;
    private IItemInteractorFactory? _interactors;
    private IItemTravelStore? _travelStore;
    private IRewardTrackManager? _rewards;
    private bool _updateNeeded;
    [Obsolete]
    public int BaseItem;
    public FreezePowerUp FreezePowerUp;
    private int _groupId;
    public int GroupId
    {
        get => _groupId;
        set
        {
            if (!Volatile.Read(ref _navigationSynchronized)) {
                _groupId = value;

                return;
            }

            lock (NavSync) {
                if (_groupId == value) {
                    return;
                }

                _groupId = value;
                NavigationInputs?.PublishCurrent(this);
            }
        }
    }
    public int InteractingBallUser;
    public int InteractingUser;
    public int InteractingUser2;
    public byte InteractionCount;
    public byte InteractionCountHelper;
    public bool MagicRemove = false;
    public bool PendingReset = false;
    private int _rotation;
    public int Rotation
    {
        get => _rotation;
        set
        {
            if (!Volatile.Read(ref _navigationSynchronized)) {
                _rotation = value;

                return;
            }

            lock (NavSync) {
                if (_rotation == value) {
                    return;
                }

                _rotation = value;
                NavigationInputs?.PublishCurrent(this);
            }
        }
    }

    public Team Team;
    public int UpdateCounter;
    public int UserId;
    public string Username = string.Empty;


    public int Value;

    private sealed record Footprint(int Length, int Width, int X, int Y, int Rotation, IReadOnlyDictionary<int, ThreeDCoord> Tiles);
    private Footprint? _footprint;

    /// <summary>
    /// The tiles past the anchor that the furni covers. Always derived from its definition, position and rotation, so no load, move or
    /// rotate path can leave it stale.
    /// </summary>
    public IReadOnlyDictionary<int, ThreeDCoord> GetAffectedTiles
    {
        get
        {
            if (Definition is not { } definition || definition.Length == 1 && definition.Width == 1) {
                return EmptyFootprint;
            }

            var (x, y, rotation) = (_getX, _getY, _rotation);
            var cached = Volatile.Read(ref _footprint);

            if (cached is not null && cached.Length == definition.Length && cached.Width == definition.Width && cached.X == x && cached.Y == y &&
                cached.Rotation == rotation) {
                return cached.Tiles;
            }

            var tiles = Gamemap.GetAffectedTiles(definition.Length, definition.Width, x, y, rotation);
            Volatile.Write(ref _footprint, new(definition.Length, definition.Width, x, y, rotation, tiles));

            return tiles;
        }
    }

    private static readonly IReadOnlyDictionary<int, ThreeDCoord> EmptyFootprint = FrozenDictionary<int, ThreeDCoord>.Empty;

    // Shared by the room's registered boxes. Placement writes can hold NavSync, so avoid calling the engine here.
    internal sealed class WiredMovement
    {
        private long _revision;
        public long Revision => Volatile.Read(ref _revision);
        public void Invalidate() => Interlocked.Increment(ref _revision);
    }

    internal volatile WiredMovement? WiredPositions;

    private void MarkWiredMovement()
    {
        if (WiredPositions is { } positions) {
            positions.Invalidate();
        }
    }

    private int _getX;
    public int GetX
    {
        get => _getX;
        set
        {
            if (!Volatile.Read(ref _navigationSynchronized)) {
                _getX = value;
                MarkWiredMovement();

                return;
            }

            lock (NavSync) {
                if (_getX == value) {
                    return;
                }

                _getX = value;
                MarkWiredMovement();
                NavigationInputs?.PublishCurrent(this);
            }
        }
    }

    private int _getY;
    public int GetY
    {
        get => _getY;
        set
        {
            if (!Volatile.Read(ref _navigationSynchronized)) {
                _getY = value;
                MarkWiredMovement();

                return;
            }

            lock (NavSync) {
                if (_getY == value) {
                    return;
                }

                _getY = value;
                MarkWiredMovement();
                NavigationInputs?.PublishCurrent(this);
            }
        }
    }

    private double _getZ;
    public double GetZ
    {
        get => _getZ;
        set
        {
            if (!Volatile.Read(ref _navigationSynchronized)) {
                _getZ = value;
                MarkWiredMovement();

                return;
            }

            lock (NavSync) {
                if (_getZ == value) {
                    return;
                }

                _getZ = value;
                MarkWiredMovement();
                NavigationInputs?.PublishCurrent(this);
            }
        }
    }

    public bool UpdateNeeded
    {
        get => _updateNeeded;
        set
        {
            if (value && GetRoom() is { } room) {
                room.GetRoomItemHandler().QueueRoomItemUpdate(this);
            }

            _updateNeeded = value;
        }
    }

    [Obsolete("Will be removed in near future. @80O")]
    public bool IsRoller { get; }

    [Obsolete("Will be removed in near future. @80O")]
    public Point Coordinate => Position;

    public Point Position => new(GetX, GetY);

    [Obsolete("Will be removed in near future. @80O")]
    public List<Point> GetCoords => OccupiedTiles;

    public List<Point> OccupiedTiles
    {
        get
        {
            var toReturn = new List<Point>
            {
                Position
            };

            foreach (var tile in GetAffectedTiles.Values) {
                toReturn.Add(new(tile.X, tile.Y));
            }

            return toReturn;
        }
    }

    /// <summary>A stacking height set by the Override Height effect; null keeps the definition's height. Not persisted.</summary>
    internal double? WiredHeightOverride { get; set; }

    public double CurrentHeight => WiredHeightOverride ?? StateHeight;

    /// <summary>The height the furni has in its current state, without the Override Height effect.</summary>
    public double StateHeight
    {
        get
        {
            if (Definition.AdjustableHeights is { Count: > 1 } heights
                && int.TryParse(LegacyDataString, out var index) && index >= 0 && index < heights.Count
                && GetZ + heights[index] >= 0) {
                return heights[index];
            }

            return Definition.Height;
        }
    }

    public double TotalHeight => GetZ + CurrentHeight;

    /// <summary>A furni whose height depends on its state keeps that state while furni stand on it, on a double-click and on Toggle State.</summary>
    internal bool StateHeldByFurniOnTop => Definition.Modes > 1 && Definition.AdjustableHeights.Count > 1 && GetRoom()?.GetGameMap() is { } map
        && OccupiedTiles.Any(tile => map.GetCoordinatedItems(tile).Any(other => !ReferenceEquals(other, this) && other.GetZ > GetZ));

    public bool IsWallItem => Definition.Type == ItemType.Wall;

    public bool IsFloorItem => Definition.Type == ItemType.Floor;

    /// <summary>A wrapped gift keeps its sender, message and look in the field where other furni keep their state.</summary>
    public bool HoldsGift => Definition.InteractionType == InteractionType.Gift;

    public Point SquareInFront
    {
        get
        {
            var sq = new Point(GetX, GetY);

            if (Rotation == 0) {
                sq.Y--;
            }
            else if (Rotation == 2) {
                sq.X++;
            }
            else if (Rotation == 4) {
                sq.Y++;
            }
            else if (Rotation == 6) {
                sq.X--;
            }

            return sq;
        }
    }

    public Point SquareBehind
    {
        get
        {
            var sq = new Point(GetX, GetY);

            if (Rotation == 0) {
                sq.Y++;
            }
            else if (Rotation == 2) {
                sq.X--;
            }
            else if (Rotation == 4) {
                sq.Y--;
            }
            else if (Rotation == 6) {
                sq.X++;
            }

            return sq;
        }
    }

    public Point SquareLeft
    {
        get
        {
            var sq = new Point(GetX, GetY);

            if (Rotation == 0) {
                sq.X++;
            }
            else if (Rotation == 2) {
                sq.Y--;
            }
            else if (Rotation == 4) {
                sq.X--;
            }
            else if (Rotation == 6) {
                sq.Y++;
            }

            return sq;
        }
    }

    public Point SquareRight
    {
        get
        {
            var sq = new Point(GetX, GetY);

            if (Rotation == 0) {
                sq.X--;
            }
            else if (Rotation == 2) {
                sq.Y++;
            }
            else if (Rotation == 4) {
                sq.X++;
            }
            else if (Rotation == 6) {
                sq.Y--;
            }

            return sq;
        }
    }

    public IFurniInteractor Interactor => (_interactors
        ?? throw new InvalidOperationException("Item must be attached to a room before accessing its interactor."))
        .Create(this, InteractionClock());

    private TimeProvider InteractionClock() => _interactionClock
        ?? throw new InvalidOperationException("A room-bound interaction clock is required.");

    internal void BindInteractionClock(TimeProvider clock) => _interactionClock = clock;

    public bool IsWired
    {
        get
        {
            if (Definition.WiredDescriptor != null) {
                return true;
            }

            switch (Definition.InteractionType) {
                case InteractionType.WiredSelector:
                case InteractionType.WiredAddon:
                case InteractionType.WiredVariable:
                case InteractionType.WiredEffect:
                case InteractionType.WiredTrigger:
                case InteractionType.WiredCondition:
                    return true;
            }

            return false;
        }
    }

    public List<Point> GetSides()
    {
        var sides = new List<Point>
        {
            SquareBehind,
            SquareInFront,
            SquareLeft,
            SquareRight,
            Position
        };

        return sides;
    }

    private long _movementGeneration;
    internal long MovementGeneration => Interlocked.Read(ref _movementGeneration);

    public void SetState(int pX, int pY, double pZ)
        => SetPlacementState(pX, pY, pZ, null);

    internal void SetPlacementState(int pX, int pY, double pZ, int? rotation)
    {
        if (!Volatile.Read(ref _navigationSynchronized)) {
            WritePlacement(pX, pY, pZ, rotation);

            return;
        }

        lock (NavSync) {
            WritePlacement(pX, pY, pZ, rotation);
            NavigationInputs?.PublishCurrent(this);
        }
    }

    // Field writes only: no room, Wired, map, database or network callbacks under NavSync.
    private void WritePlacement(int pX, int pY, double pZ, int? rotation)
    {
        if (_getX != pX || _getY != pY || !double.IsInfinity(pZ) && _getZ != pZ) {
            Interlocked.Increment(ref _movementGeneration);
        }

        _getX = pX;
        _getY = pY;

        if (!double.IsInfinity(pZ)) {
            _getZ = pZ;
        }

        MarkWiredMovement();

        if (rotation is { } direction) {
            _rotation = direction;
        }

        MagicTileHeight.Sync(this);
    }

    /// <summary>When a user last switched this room flag furni (see InteractorConfigurationSwitch).</summary>
    internal DateTimeOffset? LastSwitchUse { get; set; }
}
