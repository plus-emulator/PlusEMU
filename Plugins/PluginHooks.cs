using System.Collections.Concurrent;
using System.Diagnostics;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

/// <summary>
/// Whose time budgets a question to a plugin uses: a room, a player, or both.
/// A question about what a player does in a room uses both, so one player cannot use up the time of the room.
/// </summary>
internal readonly record struct HookScope(int RoomId, int PlayerId)
{
    public static HookScope Room(int roomId) => new(roomId, 0);

    public static HookScope Player(int playerId) => new(0, playerId);
}

/// <summary>Keeps track of how long the game has waited for plugins, per room, per player and per process.</summary>
internal sealed class HookBudgets
{
    private const int MostTracked = 20_000;

    private static readonly long RoomWindow = Stopwatch.Frequency / 20;
    private static readonly long PlayerWindow = Stopwatch.Frequency;

    private readonly ConcurrentDictionary<int, Window> _rooms = new();
    private readonly ConcurrentDictionary<int, Window> _players = new();

    public static long Ticks(int microseconds) => microseconds * Stopwatch.Frequency / 1_000_000;

    /// <summary>False when one of the budgets of this question is used up for now.</summary>
    public bool Allows(HookScope scope, Window process, PluginOptions options)
    {
        var now = Stopwatch.GetTimestamp();

        return process.Allows(now, RoomWindow, Ticks(options.ProcessHookBudgetMicroseconds))
            && (scope.RoomId == 0 || Of(_rooms, scope.RoomId).Allows(now, RoomWindow, Ticks(options.RoomHookBudgetMicroseconds)))
            && (scope.PlayerId == 0 || Of(_players, scope.PlayerId).Allows(now, PlayerWindow, Ticks(options.PlayerHookBudgetMicroseconds)));
    }

    public void Spend(HookScope scope, Window process, long now, long ticks)
    {
        process.Spend(now, RoomWindow, ticks);

        if (scope.RoomId != 0) {
            Of(_rooms, scope.RoomId).Spend(now, RoomWindow, ticks);
        }

        if (scope.PlayerId != 0) {
            Of(_players, scope.PlayerId).Spend(now, PlayerWindow, ticks);
        }
    }

    private static Window Of(ConcurrentDictionary<int, Window> windows, int id)
    {
        if (windows.TryGetValue(id, out var current)) {
            return current;
        }

        // Rooms and players come and go. Forgetting the windows only gives everyone a fresh budget once.
        if (windows.Count > MostTracked) {
            windows.Clear();
        }

        return windows.GetOrAdd(id, _ => new());
    }

    /// <summary>The time spent in the current stretch of time. A new stretch starts with nothing spent.</summary>
    internal sealed class Window
    {
        private readonly Lock _gate = new();
        private long _started;
        private long _spent;

        public bool Allows(long now, long length, long budget)
        {
            // A check never starts a new window, so it needs no lock. A stale read lets at most one more question through.
            return now - Volatile.Read(ref _started) >= length || Volatile.Read(ref _spent) < budget;
        }

        public void Spend(long now, long length, long ticks)
        {
            lock (_gate) {
                Roll(now, length);

                // A caller can resume after another question has already opened the next window.
                if (now >= _started) {
                    _spent += ticks;
                }
            }
        }

        private void Roll(long now, long length)
        {
            if (now - _started >= length) {
                _started = now;
                _spent = 0;
            }
        }
    }
}

/// <param name="Handler">The number of the hook class inside the plugin.</param>
/// <param name="CancelOnError">True when the action must be stopped if this hook gives no answer.</param>
internal readonly record struct HookTarget(string PluginId, ushort Handler, int Priority, bool CancelOnError);

internal readonly record struct ChatDecision(bool Cancelled, string Reason, string Text);

internal readonly record struct WalkDecision(bool Cancelled, string Reason);

internal readonly record struct HookDecision(bool Cancelled, string Reason);

internal enum HookOutcome
{
    Answered,

    /// <summary>The plugin runs, but there is no answer to use: it was too late, it failed, or a time budget was used up.</summary>
    NoAnswer,
    NotRunning,
}

/// <summary>The events and questions for plugins, without types of the game.</summary>
internal interface IPluginEvents
{
    void PlayerLoggedIn(in PlayerSnapshot player);

    void PlayerLoggedOut(in PlayerSnapshot player);

    void PlayerEnteredRoom(int playerId, int roomId, string roomName, int ownerId, string ownerName);

    void PlayerLeftRoom(int playerId, int roomId);

    /// <param name="targetId">The player that a whisper is for, or 0.</param>
    /// <param name="heardBy">The players the hotel sent the line to.</param>
    void PlayerChatted(int playerId, int roomId, string text, byte kind, int targetId = 0, IReadOnlyList<int>? heardBy = null);

    ChatDecision PlayerChatting(int playerId, int roomId, string text, byte kind);

    WalkDecision PlayerWalkRequested(int playerId, int roomId, int fromX, int fromY, int toX, int toY);

    /// <summary>True when a running plugin answers this question. Nothing of the question is built before.</summary>
    bool Asks(PluginHookType type);

    HookDecision FurniUsing(in FurniChange use);

    HookDecision FurniPlacing(in FurniPlacement placement);

    HookDecision FurniMoving(in FurniMove move);

    HookDecision Purchasing(in PurchaseRequest purchase);

    HookDecision RoomEntering(in PlayerRoomEntry entry);

    /// <summary>True when a running plugin asked for this event. Nothing of the event is built before.</summary>
    bool Wants(PluginEventType type);

    /// <summary>A lossy event: only a plugin that takes events at this moment gets it.</summary>
    void PlayerStepped(in StepLine step);

    /// <param name="type">One of the furni events: placed, moved, rotated, picked up or used.</param>
    void FurniChanged(PluginEventType type, in FurniChange change);

    void PurchaseCompleted(in PurchaseLine purchase);

    void TradeCompleted(int firstId, int secondId, int roomId);

    void AchievementUnlocked(int playerId, string achievement, int level);

    /// <param name="playerId">The player who changed the score, or 0.</param>
    void GameScoreChanged(int roomId, byte team, int score, int playerId);

    void RoomLoaded(int roomId, string roomName, int ownerId, string ownerName);

    /// <summary>A ball went into a goal.</summary>
    void BallScored(in BallGoal goal) { }

    /// <summary>A named message from the client of a player whom plugins know as online.</summary>
    void ClientMessage(int playerId, string name, int request, ReadOnlySpan<byte> body) { }

    /// <summary>False while no plugin process runs. State updates are not built then.</summary>
    bool HasProcesses => true;

    /// <summary>A state update for every plugin process: the avatar of the player went idle or woke up.</summary>
    void PlayerIdleChanged(int playerId, bool idle) { }

    /// <summary>A state update for every plugin process: the name, look, gender or motto of the player changed.</summary>
    void PlayerChanged(in PlayerChange change) { }

    /// <summary>Asks every running plugin that draws in photos. The questions are on their way when this returns.</summary>
    Task<IReadOnlyList<PluginPhoto>> PhotoAsync(int playerId) => Task.FromResult<IReadOnlyList<PluginPhoto>>([]);
}

/// <summary>Turns things that happen in the game into events and questions for plugins.</summary>
internal sealed class PluginEvents : IPluginEvents
{
    private static readonly long LongAgo = (long)TimeSpan.FromDays(1).TotalMicroseconds;

    private readonly PluginManager _manager;
    private readonly ConcurrentDictionary<int, long> _lastWalk = new();

    public PluginEvents(PluginManager manager) => _manager = manager;

    public void PlayerLoggedIn(in PlayerSnapshot player)
    {
        if (_manager.HasProcesses) {
            _manager.Publish(PluginEventType.PlayerLoggedIn, WireCodec.Encode(player));
        }

        _manager.ClientLoggedIn(player.Id);
    }

    public void PlayerLoggedOut(in PlayerSnapshot player)
    {
        _lastWalk.TryRemove(player.Id, out _);
        _manager.ClientLoggedOut(player.Id);

        if (_manager.HasProcesses) {
            _manager.Publish(PluginEventType.PlayerLoggedOut, WireCodec.Encode(player));
        }
    }

    public void PlayerEnteredRoom(int playerId, int roomId, string roomName, int ownerId, string ownerName)
    {
        if (_manager.HasProcesses) {
            _manager.Publish(PluginEventType.PlayerEnteredRoom, WireCodec.Encode(new PlayerRoomEntry(playerId, roomId, roomName, ownerId, ownerName)));
        }
    }

    public void PlayerLeftRoom(int playerId, int roomId)
    {
        if (_manager.HasProcesses) {
            _manager.Publish(PluginEventType.PlayerLeftRoom, WireCodec.Encode(new PlayerRoomExit(playerId, roomId)));
        }
    }

    public void PlayerChatted(int playerId, int roomId, string text, byte kind, int targetId = 0, IReadOnlyList<int>? heardBy = null)
    {
        if (_manager.HasSubscribers(PluginEventType.PlayerChatted)) {
            _manager.Publish(PluginEventType.PlayerChatted, WireCodec.Encode(new ChatLine(playerId, roomId, text, kind, targetId, [.. heardBy ?? []])));
        }
    }

    public bool Wants(PluginEventType type) => _manager.HasSubscribers(type);

    public bool HasProcesses => _manager.HasProcesses;

    public void PlayerIdleChanged(int playerId, bool idle)
    {
        if (_manager.HasProcesses) {
            _manager.Publish(PluginEventType.PlayerIdleChanged, WireCodec.Encode(new PlayerIdle(playerId, idle)));
        }
    }

    public void PlayerChanged(in PlayerChange change)
    {
        if (_manager.HasProcesses) {
            _manager.Publish(PluginEventType.PlayerChanged, WireCodec.Encode(change));
        }
    }

    public void PlayerStepped(in StepLine step)
    {
        if (_manager.HasSubscribers(PluginEventType.PlayerStepped)) {
            _manager.PublishLossy(PluginEventType.PlayerStepped, WireCodec.Encode(step));
        }
    }

    public void FurniChanged(PluginEventType type, in FurniChange change) => Tell(type, change);

    public void PurchaseCompleted(in PurchaseLine purchase) => Tell(PluginEventType.PurchaseCompleted, purchase);

    public void TradeCompleted(int firstId, int secondId, int roomId) => Tell(PluginEventType.TradeCompleted, new TradeLine(firstId, secondId, roomId));

    public void AchievementUnlocked(int playerId, string achievement, int level) => Tell(PluginEventType.AchievementUnlocked, new AchievementLine(playerId, achievement, level));

    public void GameScoreChanged(int roomId, byte team, int score, int playerId) => Tell(PluginEventType.GameScoreChanged, new ScoreLine(roomId, team, score, playerId));

    public void RoomLoaded(int roomId, string roomName, int ownerId, string ownerName) => Tell(PluginEventType.RoomLoaded, new RoomLoad(roomId, roomName, ownerId, ownerName));

    public void BallScored(in BallGoal goal) => Tell(PluginEventType.BallScored, goal);

    public void ClientMessage(int playerId, string name, int request, ReadOnlySpan<byte> body) => _manager.ClientMessage(playerId, name, request, body);

    public Task<IReadOnlyList<PluginPhoto>> PhotoAsync(int playerId) => _manager.PhotoAsync(playerId);

    private void Tell<TBody>(PluginEventType type, in TBody body) where TBody : struct, IWireBody<TBody>
    {
        if (_manager.HasSubscribers(type)) {
            _manager.Publish(type, WireCodec.Encode(body));
        }
    }

    /// <summary>Asks the plugins before a chat line is shown. Each plugin sees the text as the plugin before it left it.</summary>
    public ChatDecision PlayerChatting(int playerId, int roomId, string text, byte kind)
    {
        byte[]? question = null;

        foreach (var target in _manager.HookTargets(PluginHookType.PlayerChatting)) {
            question ??= WireCodec.Encode(new ChatLine(playerId, roomId, text, kind, 0, []));
            var answer = Ask<ChatAnswer>(target, PluginHookType.PlayerChatting, question, new(roomId, playerId), out var stop);

            if (stop || answer is { Cancelled: true }) {
                return new(true, answer?.Reason ?? "", text);
            }

            if (answer?.Text is { } changed && changed != text) {
                text = changed;
                question = null;
            }
        }

        return new(false, "", text);
    }

    /// <summary>Asks the plugins before a player starts to walk.</summary>
    public WalkDecision PlayerWalkRequested(int playerId, int roomId, int fromX, int fromY, int toX, int toY)
    {
        var targets = _manager.HookTargets(PluginHookType.PlayerWalkRequested);

        if (targets.Count == 0) {
            return new(false, "");
        }

        var now = Stopwatch.GetTimestamp();
        var sinceLast = _lastWalk.TryGetValue(playerId, out var last) ? (long)Stopwatch.GetElapsedTime(last, now).TotalMicroseconds : LongAgo;
        var request = WireCodec.Encode(new WalkRequest(playerId, roomId, fromX, fromY, toX, toY, sinceLast));

        foreach (var target in targets) {
            var answer = Ask<CancelAnswer>(target, PluginHookType.PlayerWalkRequested, request, new(roomId, playerId), out var stop);

            if (stop || answer is { Cancelled: true }) {
                return new(true, answer?.Reason ?? "");
            }
        }

        // The time counts from the last request that was let through, so a player who clicks fast still gets to walk.
        _lastWalk[playerId] = now;

        return new(false, "");
    }

    public bool Asks(PluginHookType type) => _manager.HookTargets(type).Count > 0;

    public HookDecision FurniUsing(in FurniChange use) => Decide(PluginHookType.FurniUsing, use, new(use.RoomId, use.PlayerId));

    public HookDecision FurniPlacing(in FurniPlacement placement) => Decide(PluginHookType.FurniPlacing, placement, new(placement.RoomId, placement.PlayerId));

    public HookDecision FurniMoving(in FurniMove move) => Decide(PluginHookType.FurniMoving, move, new(move.RoomId, move.PlayerId));

    public HookDecision Purchasing(in PurchaseRequest purchase) => Decide(PluginHookType.Purchasing, purchase, HookScope.Player(purchase.PlayerId));

    // The player is not in the room yet, and a teleport asks from the pass of the room it leaves. So only the player's budget counts.
    public HookDecision RoomEntering(in PlayerRoomEntry entry) => Decide(PluginHookType.RoomEntering, entry, HookScope.Player(entry.PlayerId));

    /// <summary>Asks the plugins one by one until one stops the action.</summary>
    private HookDecision Decide<TQuestion>(PluginHookType type, in TQuestion body, HookScope scope) where TQuestion : struct, IWireBody<TQuestion>
    {
        var targets = _manager.HookTargets(type);

        if (targets.Count == 0) {
            return new(false, "");
        }

        var question = WireCodec.Encode(body);

        foreach (var target in targets) {
            var answer = Ask<CancelAnswer>(target, type, question, scope, out var stop);

            if (stop || answer is { Cancelled: true }) {
                return new(true, answer?.Reason ?? "");
            }
        }

        return new(false, "");
    }

    /// <summary>Asks one plugin. <paramref name="stop"/> is true when the plugin must answer and did not.</summary>
    private TAnswer? Ask<TAnswer>(HookTarget target, PluginHookType type, byte[] question, HookScope scope, out bool stop) where TAnswer : struct, IWireBody<TAnswer>
    {
        var outcome = _manager.Ask(target.PluginId, (ushort)type, question, scope, out var answer, target.Handler);
        stop = outcome == HookOutcome.NoAnswer && target.CancelOnError;

        if (outcome != HookOutcome.Answered) {
            return null;
        }

        try {
            return WireCodec.Decode<TAnswer>(answer);
        }
        catch (WireFormatException) {
            // A malformed message ends the plugin process, like every other malformed message. The answer is not used.
            _manager.EndProcessOf(target.PluginId, $"An answer of the plugin '{target.PluginId}' could not be read.");
            stop = target.CancelOnError;

            return null;
        }
    }
}
