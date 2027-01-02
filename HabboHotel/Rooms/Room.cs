using System.Collections.Concurrent;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Achievements;
using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Outgoing.Rooms.Avatar;
using Plus.Core;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Data.Moodlight;
using Plus.HabboHotel.Items.Data.Toner;
using Plus.HabboHotel.Rooms.Games;
using Plus.HabboHotel.Rooms.Games.Banzai;
using Plus.HabboHotel.Rooms.Games.Football;
using Plus.HabboHotel.Rooms.Games.Freeze;
using Plus.HabboHotel.Rooms.Games.Teams;
using Plus.HabboHotel.Rooms.Instance;
using Plus.HabboHotel.Rooms.PathFinding;
using Plus.Plugins;

namespace Plus.HabboHotel.Rooms;

public partial class Room
{
    private readonly IReadOnlyList<IRoomComponent> _components;
    private int _initiated;
    private RoomData? _data;
    private BansComponent? _bansComponent;
    private FilterComponent? _filterComponent;
    private readonly Dictionary<uint, List<RoomUser>> _tents = [];
    private TradingComponent? _tradingComponent;
    private WiredComponent _wiredComponent;
    private BattleBanzai? _banzai;
    private Freeze? _freeze;
    private GameItemHandler? _gameItemHandler;
    private GameManager? _gameManager;

    private Gamemap _gamemap;
    private RoomItemHandling _roomItemHandling;

    private RoomUserManager _roomUserManager;
    private TimeProvider? _interactionClock;
    private IRoomUserSnapshotService _userSnapshots;
    private Soccer? _soccer;
    private IceTagGame? _iceTag;

    public bool IsCrashed;
    public DateTimeOffset? LastRegenerationAt;
    // The room's Wired timer, read by the elapsed-time conditions and @wired_timer. It starts when the room loads.
    public DateTimeOffset LastTimerResetAt;
    private DateTimeOffset? _timerRestartAt;
    public bool MDisposed;
    public MoodlightData? MoodlightData;

    public ConcurrentDictionary<int, DateTimeOffset> MutedUsers = new();

    public Task ProcessTask = Task.CompletedTask;

    private static readonly TimeSpan LongestOutsideWait = TimeSpan.FromSeconds(5);
    private static readonly int SaveInterval = (int)(TimeSpan.FromSeconds(30) / RoomCycle.Interval);
    private int _saveTick;
    private Task? _regularSave;

    internal int CycleSlot;
    internal double FullRequestedAt;
    internal int PassChecks = -1;
    private object? _navigationSync;
    private object? _monsterPlantSync;
    internal object MonsterPlantSync => LazyInitializer.EnsureInitialized(ref _monsterPlantSync);
    internal object NavigationSync => LazyInitializer.EnsureInitialized(ref _navigationSync);
    // Only the entrant count and the idle close are decided under this lock, so a room tick may take it while it holds NavigationSync.
    private object? _entrySync;
    private object EntrySync => LazyInitializer.EnsureInitialized(ref _entrySync);
    private int _entrants;
    private bool _closingIdle;
    public bool RoomMuted;

    public TeamManager? Teambanzai;
    public TeamManager? Teamfreeze;

    public TonerData? TonerData;

    public List<int> UsersWithRights = [];

    private readonly ILogger<RoomNavigation> _navigationLogger;
    private readonly ILogger _wiredLogger;
    private readonly IAchievementManager _achievements;
    private readonly IRoomManager _rooms;
    private readonly IGroupManager? _groups;
    private readonly IGamePlugins? _plugins;

    public Room(RoomData data, IEnumerable<IRoomComponent> components, ILogger<RoomNavigation> navigationLogger, ILogger wiredLogger, IAchievementManager achievements, IRoomManager rooms,
        IGroupManager? groups = null, IGamePlugins? plugins = null)
    {
        _plugins = plugins;
        _data = data;
        _components = components.OrderBy(component => component.Order).ToArray();
        _navigationLogger = navigationLogger;
        _wiredLogger = wiredLogger;
        _achievements = achievements;
        _rooms = rooms;
        _groups = groups;
    }


    internal IGroupManager? Groups => _groups;

    // Guild furniture shows its group's badge and colours.
    internal GuildFurnitureAppearance? FindGuildAppearance(int groupId) => GuildFurnitureAppearance.Find(_groups, groupId);

    /// <summary>The plugins, for what happens in this room. Null in a hotel without the plugin system.</summary>
    internal IGamePlugins? Plugins => _plugins;

    /// <summary>The hotel's achievements, for wired boxes that progress them.</summary>
    internal IAchievementManager Achievements => _achievements;

    /// <summary>The loaded rooms, for wired link deliveries to other rooms.</summary>
    internal IRoomManager Rooms => _rooms;

    public RoomData Data => _data ??= new RoomData();
    public static implicit operator RoomData(Room room) => room.Data;
    internal IReadOnlyList<IRoomComponent> Components => _components;

    public void Initiate()
    {
        if (Interlocked.Exchange(ref _initiated, 1) != 0) {
            throw new InvalidOperationException($"Room {Data.Id} has already been initiated.");
        }

        foreach (var component in _components) {
            component.Initiate(this);
        }

        foreach (var component in _components) {
            component.Initiated();
        }

        // Room Initialized (wf_trg_room_initializes) fires once the furniture, bots and pets are all loaded. A stack that fails must
        // not stop the room from loading.
        try {
            GetWired().RoomInitialized();
        }
        catch (Exception error) {
            _wiredLogger?.LogError(error, "Room Initialized failed while loading room {RoomId}.", Data.Id);
        }
    }

    internal void SetRuntime(Gamemap gamemap, RoomItemHandling items, RoomUserManager users,
        WiredComponent wired, IRoomUserSnapshotService userSnapshots, TimeProvider interactionClock)
    {
        Unloaded = false;
        IdleTime = 0;
        RoomMuted = false;
        _gamemap = gamemap;
        _roomItemHandling = items;
        _roomUserManager = users;
        _wiredComponent = wired;
        _userSnapshots = userSnapshots;
        _interactionClock = interactionClock;
        var loadedAt = interactionClock.GetUtcNow();
        LastRegenerationAt = loadedAt;
        LastTimerResetAt = loadedAt;
    }

    private Music.RoomMusicComponent? _music;
    public Music.RoomMusicComponent Music => _music ?? throw new InvalidOperationException("The room music component has not been initialized.");
    internal void SetMusic(Music.RoomMusicComponent music) => _music = music;

    /// <summary>The line of players who wait for a place. Null in a room that was built without one.</summary>
    public Queue.RoomQueue? Queue { get; private set; }
    internal void SetQueue(Queue.RoomQueue queue) => Queue = queue;

    internal Raids.RoomRaids? Raids { get; private set; }
    internal void SetRaids(Raids.RoomRaids raids) => Raids = raids;

    internal void SetBans(BansComponent bans) => _bansComponent = bans;
    internal void SetFilter(FilterComponent filter) => _filterComponent = filter;
    internal void SetTrading(TradingComponent trading) => _tradingComponent = trading;

    internal ILogger<RoomNavigation> NavigationLogger => _navigationLogger;
    internal ILogger WiredLogger => _wiredLogger;
    internal TimeProvider InteractionClock => _interactionClock
        ?? throw new InvalidOperationException("The room interaction clock has not been initialized.");
    internal TimeProvider RuntimeClock => InteractionClock;

    public uint Id { get => Data.Id; set => Data.Id = value; }
    public string Name { get => Data.Name; set => Data.Name = value; }
    public string ModelName { get => Data.ModelName; set => Data.ModelName = value; }
    public string OwnerName { get => Data.OwnerName; set => Data.OwnerName = value; }
    public int OwnerId { get => Data.OwnerId; set => Data.OwnerId = value; }
    public string Password { get => Data.Password; set => Data.Password = value; }
    public int Score { get => Data.Score; set => Data.Score = value; }
    public RoomAccess Access { get => Data.Access; set => Data.Access = value; }
    public string Type { get => Data.Type; set => Data.Type = value; }
    public int UsersMax { get => Data.UsersMax; set => Data.UsersMax = value; }
    public int UsersNow { get => Data.UsersNow; set => Data.UsersNow = value; }
    public int Category { get => Data.Category; set => Data.Category = value; }
    public string Description { get => Data.Description; set => Data.Description = value; }
    public List<string> Tags => Data.Tags;
    public string Floor { get => Data.Floor; set => Data.Floor = value; }
    public string Landscape { get => Data.Landscape; set => Data.Landscape = value; }
    public bool AllowPets { get => Data.AllowPets; set => Data.AllowPets = value; }
    public bool AllowPetsEating { get => Data.AllowPetsEating; set => Data.AllowPetsEating = value; }
    public bool RoomBlockingEnabled { get => Data.RoomBlockingEnabled; set => Data.RoomBlockingEnabled = value; }
    public bool Hidewall { get => Data.Hidewall; set => Data.Hidewall = value; }
    public int WallThickness { get => Data.WallThickness; set => Data.WallThickness = value; }
    public int FloorThickness { get => Data.FloorThickness; set => Data.FloorThickness = value; }
    public string Wallpaper { get => Data.Wallpaper; set => Data.Wallpaper = value; }
    public int WhoCanMute { get => Data.WhoCanMute; set => Data.WhoCanMute = value; }
    public int WhoCanBan { get => Data.WhoCanBan; set => Data.WhoCanBan = value; }
    public int WhoCanKick { get => Data.WhoCanKick; set => Data.WhoCanKick = value; }
    public int ChatMode { get => Data.ChatMode; set => Data.ChatMode = value; }
    public int ChatSize { get => Data.ChatSize; set => Data.ChatSize = value; }
    public int ChatSpeed { get => Data.ChatSpeed; set => Data.ChatSpeed = value; }
    public int ExtraFlood { get => Data.ExtraFlood; set => Data.ExtraFlood = value; }
    public int ChatDistance { get => Data.ChatDistance; set => Data.ChatDistance = value; }
    public int TradeSettings { get => Data.TradeSettings; set => Data.TradeSettings = value; }
    public bool PushEnabled { get => Data.PushEnabled; set => Data.PushEnabled = value; }
    public bool PullEnabled { get => Data.PullEnabled; set => Data.PullEnabled = value; }
    public bool SuperPushEnabled { get => Data.SuperPushEnabled; set => Data.SuperPushEnabled = value; }
    public bool SuperPullEnabled { get => Data.SuperPullEnabled; set => Data.SuperPullEnabled = value; }
    public bool EnablesEnabled { get => Data.EnablesEnabled; set => Data.EnablesEnabled = value; }
    public bool RespectNotificationsEnabled { get => Data.RespectNotificationsEnabled; set => Data.RespectNotificationsEnabled = value; }
    public bool PetMorphsAllowed { get => Data.PetMorphsAllowed; set => Data.PetMorphsAllowed = value; }
    public int SalePrice { get => Data.SalePrice; set => Data.SalePrice = value; }
    public bool ReverseRollers { get => Data.ReverseRollers; set => Data.ReverseRollers = value; }
    public bool LayEnabled { get => Data.LayEnabled; set => Data.LayEnabled = value; }
    public bool HideWired { get => Data.HideWired; set => Data.HideWired = value; }
    public RoomBehaviorSettings Behavior { get => Data.Behavior; set => Data.Behavior = value; }
    public bool DiagonalSqueeze { get => Data.DiagonalSqueeze; set => Data.DiagonalSqueeze = value; }
    public RoomModel Model { get => Data.Model; set => Data.Model = value; }
    public RoomPromotion? Promotion { get => Data.Promotion; set => Data.Promotion = value; }
    public Plus.HabboHotel.Groups.Group? Group { get => Data.Group; set => Data.Group = value; }
    public bool HasActivePromotion => Data.HasActivePromotion;
    public void EndPromotion() => Data.EndPromotion();

    public bool Unloaded { get; set; }
    public int IdleTime { get; set; }

    public List<string> WordFilterList { get; set; } = [];

    public int UserCount => _roomUserManager.GetRoomUsers().Count;

    public uint RoomId => Id;

    public bool CanTradeInRoom => true;

    public Gamemap GetGameMap() => _gamemap;
    internal IceTagGame GetIceTag() => LazyInitializer.EnsureInitialized(ref _iceTag, () => new(this, _achievements, InteractionClock));
    internal void IceTagLeave(RoomUser user) => _iceTag?.Leave(user);
    internal void IceTagAdmitted(Item item)
    {
        if (item.Definition.InteractionType == InteractionType.IceTagPole) {
            GetIceTag().RegisterPole(item);
        }
    }
    internal int UpdateIceTag(RoomUser user, Item? field) => field != null ? GetIceTag().Update(user, field) : _iceTag?.Update(user, null) ?? -1;
    internal void IceTagLookTo(RoomUser user, int x, int y) => _iceTag?.LookTo(user, x, y);

    public RoomItemHandling GetRoomItemHandler()
    {
        return _roomItemHandling;
    }

    public RoomUserManager GetRoomUserManager() => _roomUserManager;

    public Soccer GetSoccer()
    {
        if (_soccer == null) {
            _soccer = new(this);
        }

        return _soccer;
    }

    public TeamManager GetTeamManagerForBanzai()
    {
        if (Teambanzai == null) {
            Teambanzai = TeamManager.CreateTeam("banzai");
        }

        return Teambanzai;
    }

    public TeamManager GetTeamManagerForFreeze()
    {
        if (Teamfreeze == null) {
            Teamfreeze = TeamManager.CreateTeam("freeze");
        }

        return Teamfreeze;
    }

    public BattleBanzai GetBanzai()
    {
        if (_banzai == null) {
            _banzai = new(this, RuntimeClock, _achievements);
        }

        return _banzai;
    }

    public Freeze GetFreeze()
    {
        if (_freeze == null) {
            _freeze = new(this);
        }

        return _freeze;
    }

    public GameManager GetGameManager()
    {
        if (_gameManager == null) {
            _gameManager = new(this, RuntimeClock);
        }

        return _gameManager;
    }

    public GameItemHandler GetGameItemHandler()
    {
        if (_gameItemHandler == null) {
            _gameItemHandler = new(this);
        }

        return _gameItemHandler;
    }

    public bool GotSoccer() => _soccer != null;

    public bool GotBanzai() => _banzai != null;

    public bool GotFreeze() => _freeze != null;

    public void ClearTags()
    {
        Tags.Clear();
    }

    public void AddTagRange(List<string> tags)
    {
        Tags.AddRange(tags);
    }

    public FilterComponent GetFilter() => _filterComponent ?? throw new InvalidOperationException("The room filter component has not been initialized.");

    public WiredComponent GetWired() => _wiredComponent;

    public BansComponent GetBans() => _bansComponent ?? throw new InvalidOperationException("The room bans component has not been initialized.");

    public TradingComponent GetTrading() => _tradingComponent ?? throw new InvalidOperationException("The room trading component has not been initialized.");

    public bool CheckRights(GameClient? session) => CheckRights(session, false);

    public bool CheckRights(GameClient? session, bool requireOwnership, bool checkForGroups = false)
    {
        try {
            if (session == null || session.GetHabbo() == null) {
                return false;
            }

            if (session.GetHabbo().Id == OwnerId && Type == "private") {
                return true;
            }

            if (session.GetHabbo().Access.Can(PermissionKeys.RoomOwnerAny)) {
                return true;
            }

            if (!requireOwnership && Type == "private") {
                if (session.GetHabbo().Access.Can(PermissionKeys.RoomRightsAny)) {
                    return true;
                }

                if (UsersWithRights?.Contains(session.GetHabbo().Id) == true) {
                    return true;
                }
            }

            if (!requireOwnership && checkForGroups && Type == "private") {
                if (Group == null) {
                    return false;
                }

                if (Group.IsAdmin(session.GetHabbo().Id)) {
                    return true;
                }

                if (Group.AdminOnlyDeco == 0) {
                    if (Group.IsMember(session.GetHabbo().Id)) {
                        return true;
                    }
                }
            }
        }
        catch (Exception e) {
            ExceptionLogger.LogException(e);
        }

        return false;
    }

    // Group membership alone only lets a member decorate. Admin powers need a group admin.
    public bool IsGroupAdmin(GameClient? session) =>
        Type == "private" && Group != null && session?.GetHabbo() is { } habbo && Group.IsAdmin(habbo.Id);

    internal void OnGoalScored(RoomUser kicker)
    {
        kicker.UnIdle();
        kicker.DanceId = 0;

        if (kicker.GetClient() is { } client) {
            _achievements.ProgressAchievement(client, "ACH_FootballGoalScored", 1);
        }

        SendPacket(new ActionComposer(kicker.VirtualId, 1));
    }

    // An empty room unloads after about 33 seconds: 66 cycles of 500 ms.
    private const int IdleCyclesBeforeUnload = 66;

    public bool CheckMute(GameClient session, DateTimeOffset now)
    {
        if (MutedUsers.TryGetValue(session.GetHabbo().Id, out var mutedUntil)) {
            if (now >= mutedUntil) {
                MutedUsers.TryRemove(new KeyValuePair<int, DateTimeOffset>(session.GetHabbo().Id, mutedUntil));
            }
            else {
                return true;
            }
        }

        if (session.GetHabbo().TimeMuted > 0 || RoomMuted && session.GetHabbo().Username != OwnerName) {
            return true;
        }

        return false;
    }

    public IEnumerable<Item> VisibleFloorItems
    {
        get
        {
            var hiding = FurniVisibility.Capture(this);

            return GetRoomItemHandler().GetFloor.Where(item => (!HideWired || !item.IsWired) && !FurniVisibility.Hides(hiding, item));
        }
    }

    public IEnumerable<Item> VisibleWallItems
    {
        get
        {
            var hiding = FurniVisibility.Capture(this);

            return GetRoomItemHandler().GetWall.Where(item => !FurniVisibility.Hides(hiding, item));
        }
    }

    internal bool HoldsWiredMovements => _wiredComponent?.HoldsMovements == true;

    public void Dispose()
    {
        DisposeExecutorRoom();

        return;
    }

    private void DisposeExecutorRoom()
    {
        lock (NavigationSync) {

            if (MDisposed) {
                return;
            }

            IsCrashed = false;
            MDisposed = true;
            _regularSave?.GetAwaiter().GetResult();
            _gamemap?.Navigation?.Shutdown();
            _gamemap?.ClosePlacementUpdates();
            RemoveRemainingUsers();
            Queue?.Close();
            DisposeCompletedTask();
            ClearRoomCollections();
            DisposeGames();
            DisposeMapAndTeams();
            DisposeRoomManagers();
            ClearRoomComponents();
        }
    }

    private void RemoveRemainingUsers()
    {
        if (_roomUserManager == null) {
            return;
        }

        foreach (var user in _roomUserManager.GetRoomUsers().ToList()) {
            var client = user?.GetClient();

            if (client != null) {

                _roomUserManager.RemoveUserFromRoom(client, true);
            }
        }
    }

    private void DisposeCompletedTask()
    {
        try {
            if (ProcessTask is { IsCompleted: true } completed && !ReferenceEquals(completed, Task.CompletedTask)) {
                completed.Dispose();
            }
        }
        catch { }
    }

    private void ClearRoomCollections()
    {

        TonerData = null;
        MoodlightData = null;

        if (MutedUsers.Count > 0) {
            MutedUsers.Clear();
        }

        _tents.Clear();
        UsersWithRights.Clear();
    }

    private void DisposeGames()
    {

        if (_gameManager != null) {
            _gameManager.Dispose();
            _gameManager = null;
        }

        if (_freeze != null) {
            _freeze.Dispose();
            _freeze = null;
        }

        if (_soccer != null) {
            _soccer.Dispose();
            _soccer = null;
        }

        if (_banzai != null) {
            _banzai.Dispose();
            _banzai = null;
        }
    }

    private void DisposeMapAndTeams()
    {

        if (_gamemap != null) {
            _gamemap.Dispose();
            _gamemap = null;
        }

        if (_gameItemHandler != null) {
            _gameItemHandler.Dispose();
            _gameItemHandler = null;
        }

        if (Teambanzai != null) {
            Teambanzai.Dispose();
            Teambanzai = null;
        }

        if (Teamfreeze != null) {
            Teamfreeze.Dispose();
            Teamfreeze = null;
        }
    }

    private void DisposeRoomManagers()
    {

        if (_roomUserManager != null) {
            _roomUserManager.Dispose();
            _roomUserManager = null;
        }

        if (_roomItemHandling != null) {
            _roomItemHandling.Dispose();
            _roomItemHandling = null;
        }
    }

    private void ClearRoomComponents()
    {

        WordFilterList = [];

        _filterComponent?.Cleanup();
        _wiredComponent?.Cleanup();
        _bansComponent?.Cleanup();
        _tradingComponent?.Cleanup();
    }
}
