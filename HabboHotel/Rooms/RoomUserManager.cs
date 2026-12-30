using Plus.Core.Settings;
using System.Collections.Concurrent;
using Plus.Core;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.Chat.Emotions;

namespace Plus.HabboHotel.Rooms;

public partial class RoomUserManager
{
    private readonly object _cycleSync = new();
    private readonly ConcurrentQueue<(int X, int Y, RoomUser Speaker, Func<RoomUser, bool>? Hears)> _headTurnRequests = new();
    // Owned by the room tick: each turned head goes back to the body at ResetTick, if it is still Head.
    private readonly List<(int X, int Y, RoomUser Speaker, Func<RoomUser, bool>? Hears)> _headTurnBatch = [];
    private readonly Dictionary<RoomUser, (long ResetTick, int Head)> _headTurns = new();
    private long _headTurnTick;
    // The head goes back 5000 ms after the status update that showed the turn.
    private static readonly int HeadTurnTicks = (int)(TimeSpan.FromSeconds(5) / RoomCycle.Interval);
    private volatile bool _disposed;

    private readonly ConcurrentDictionary<int, RoomUser> _bots;
    private readonly ConcurrentDictionary<int, RoomUser> _pets;

    private int _primaryPrivateUserId;
    private readonly Room _room;
    private readonly IRoomUserStore _store;
    private readonly TimeProvider _clock;
    private readonly IRewardTrackManager _rewards;
    private readonly IChatEmotionsManager _chatEmotions;
    private readonly IBotAiFactory _botAiFactory;
    private readonly IGameClientManager _clients;
    private readonly IItemTravelStore _travelStore;
    private readonly ISettingsManager _settings;
    private readonly ConcurrentDictionary<int, RoomUser> _users;

    public int UserCount;


    public RoomUserManager(Room room, IRoomUserStore store, TimeProvider clock, IRewardTrackManager rewards,
        IChatEmotionsManager chatEmotions, IBotAiFactory botAiFactory, IGameClientManager clients, IItemTravelStore travelStore,
        ISettingsManager settings)
    {
        _room = room;
        _store = store;
        _clock = clock;
        _rewards = rewards;
        _chatEmotions = chatEmotions;
        _botAiFactory = botAiFactory;
        _clients = clients;
        _travelStore = travelStore;
        _settings = settings;
        _users = new();
        _pets = new();
        _bots = new();
        _primaryPrivateUserId = 0;
        PetCount = 0;
        UserCount = 0;
    }

    /// <summary>Every user, bot and pet that comes into the room takes the next VirtualId, so this counts the visits started so far.</summary>
    internal int Visits => Volatile.Read(ref _primaryPrivateUserId);

    public int PetCount { get; private set; }

    private void PublishSpawn(RoomUser actor)
    {

        _users.TryAdd(actor.InternalRoomId, actor);
        AdmitSpawn(actor);
    }

    private void AdmitSpawn(RoomUser actor)
    {
        _room.GetGameMap().Navigation!.Admit(actor);
    }

    public RoomUser? GetUserForSquare(int x, int y) => _room.GetGameMap().GetRoomUsers(new(x, y)).FirstOrDefault();

    public void UpdateUserCount(int count)
    {
        UserCount = count;
        _room.UsersNow = count;
        _store.UpdateUserCount(_room.RoomId, count);
    }

    internal bool IsCurrentActor(RoomUser user) =>
        !_disposed && _room is { } room && user.IsAttachedTo(room)
        && ReferenceEquals(_users?.GetValueOrDefault(user.VirtualId), user);

    internal bool IsCurrentVisit(RoomUser user, GameClient? session) =>
        IsCurrentActor(user) && (session == null ? user.Temporary != null
            : ReferenceEquals(user.GetClient(), session) && ReferenceEquals(session.GetHabbo()?.CurrentRoom, _room));

    public RoomUser? GetRoomUserByVirtualId(int virtualId)
    {
        RoomUser? user = null;

        if (!_users.TryGetValue(virtualId, out user)) {
            return null;
        }

        return user;
    }

    public RoomUser? GetRoomUserByHabbo(int id)
    {
        var user = GetUserList().FirstOrDefault(x => !x.IsBot && x.HabboId == id);

        if (user != null) {
            return user;
        }

        return null;
    }

    private static bool IsPlayer(RoomUser actor) => !actor.IsBot && actor.Temporary == null;

    internal bool HasPlayers() => _users.Any(static entry => IsPlayer(entry.Value));

    public List<RoomUser> GetRoomUsers()
    {
        var users = new List<RoomUser>();

        foreach (var entry in _users) {
            if (IsPlayer(entry.Value)) {
                users.Add(entry.Value);
            }
        }

        return users;
    }

    public List<RoomUser> GetRoomUsersWithPermission(string permission)
    {
        var returnList = new List<RoomUser>();

        foreach (var user in GetUserList().ToList()) {
            if (user == null) {
                continue;
            }

            if (!user.IsBot && user.GetClient()?.GetHabbo()?.Access.Can(permission) == true) {
                returnList.Add(user);
            }
        }

        return returnList;
    }

    public RoomUser? GetRoomUserByHabbo(string pName)
    {
        var user = GetUserList().FirstOrDefault(x =>
            x.GetClient()?.GetHabbo()?.Username.Equals(pName, StringComparison.OrdinalIgnoreCase) == true);

        if (user != null) {
            return user;
        }

        return null;
    }

    private bool IsValid(RoomUser? user)
    {
        if (user == null || _disposed || !user.IsAttachedTo(_room)) {
            return false;
        }

        if (user.IsBot || user.Temporary != null) {
            return true;
        }

        return user.GetClient()?.GetHabbo()?.CurrentRoom == _room;
    }

    /// <summary>The CloseConnection reason for an idle kick or a walk onto the door tile.</summary>
    internal const short HotelViewCloseReason = 2;

    internal bool ValidateMovementActor(RoomUser actor)
    {
        if (_disposed) {
            return false;
        }

        var valid = IsValid(actor);

        if (valid && !actor.NeedsAutokick) {
            return true;
        }

        var client = actor.GetClient();

        if (client?.GetHabbo()?.CurrentRoom == _room) {
            RemoveUserFromRoom(client, true, closeReason: valid ? HotelViewCloseReason : null);
        }
        else {
            RemoveAbandonedRoomUser(actor);
        }

        return false;
    }

    public void OnCycle()
    {
        lock (_cycleSync) {
            if (_disposed) {
                return;
            }

            ExpireForwardArrivalEffects();
            CycleHeadTurns();
            _room.GetGameMap().Navigation!.Executor.Tick();
            _room.GetGameMap().Navigation!.TickMounts();
        }
    }

    // A unit can speak from a packet thread or from inside the actor tick, so its line is queued and the room tick turns the heads
    // before the actors move. A line said during the tick then shows on the following status update, as on Habbo.
    /// <param name="hears">Who hears the line, or null for everyone.</param>
    internal void TurnHeadsToward(RoomUser speaker, Func<RoomUser, bool>? hears = null) => _headTurnRequests.Enqueue((speaker.X, speaker.Y, speaker, hears));

    internal void CycleHeadTurns()
    {
        if (_headTurns.Count == 0 && _headTurnRequests.IsEmpty) {
            return;
        }

        _headTurnTick++;

        foreach (var (user, turn) in _headTurns) {
            if (turn.ResetTick > _headTurnTick && user.IsAttachedTo(_room)) {
                continue;
            }

            _headTurns.Remove(user);

            if (user.RotHead == turn.Head && user.RotHead != user.RotBody) {
                user.RotHead = user.RotBody;
                user.UpdateNeeded = true;
            }
        }

        while (_headTurnRequests.TryDequeue(out var request)) {
            _headTurnBatch.Add(request);
        }

        if (_headTurnBatch.Count == 0) {
            return;
        }

        // One pass over the room for every line said since the last tick; a later line wins.
        foreach (var (_, user) in _users) {
            if (user.IsBot) {
                continue;
            }

            foreach (var (x, y, speaker, hears) in _headTurnBatch) {
                if (!ReferenceEquals(user, speaker) && hears?.Invoke(user) != false && user.LookToward(x, y) is { } head) {
                    _headTurns[user] = (_headTurnTick + HeadTurnTicks, head);
                }
            }
        }

        _headTurnBatch.Clear();
    }

    private void ExpireForwardArrivalEffects()
    {
        foreach (var user in GetUserList()) {
            if (user?.ForwardArrivalEffect is not { } arrival) {
                continue;
            }

            if (arrival.TicksLeft > 1) {
                user.ForwardArrivalEffect = (arrival.TicksLeft - 1, arrival.Restore);

                continue;
            }

            user.ForwardArrivalEffect = null;

            if (user.CurrentEffect == WiredRoomForwarding.TeleportEffectId) {
                user.ApplyEffect(arrival.Restore);
            }
        }
    }

    public ICollection<RoomUser> GetUserList() => _users.Values;

    public void Dispose()
    {
        var room = _room;

        if (room == null) {
            return;
        }

        // Match the tick's lock order: the room, then the cycle.
        lock (room.NavigationSync)
            lock (_cycleSync) {
                if (_disposed) {
                    return;
                }

                _disposed = true;
                ReleaseTemporaryAvatarsOnDispose();
                DisposeUsers();
            }
    }

    private void DisposeUsers()
    {
        var users = _users.Values.ToArray();

        try {
            _room.GetGameMap()?.Navigation?.Shutdown();

            foreach (var user in users) {
                _room.IceTagLeave(user);
                _room.GetWired()?.BeforeActorLeaves(user);
            }

            // Keep each save independent so a failed write cannot skip the remaining teardown.
            try {
                UpdatePets();
            }
            catch (Exception e) {
                ExceptionLogger.LogCriticalException(e);
            }

            try {
                UpdateBots();
            }
            catch (Exception e) {
                ExceptionLogger.LogCriticalException(e);
            }

            _room.UsersNow = 0;

            try {
                _store.UpdateUserCount(_room.Id, 0);
            }
            catch (Exception e) {
                ExceptionLogger.LogCriticalException(e);
            }
        }
        finally {
            _users.Clear();
            _pets.Clear();
            _bots.Clear();
            UserCount = 0;
            PetCount = 0;

            foreach (var user in users) {
                user.BotAi?.Detach(_room, user);
                user.PetData?.Detach(_room);
                user.Dispose();
            }
        }
    }
}
