using System.Collections.Concurrent;
using System.Diagnostics;

namespace Plus.Plugins;

/// <summary>Whose time budget a question to a plugin uses: a room, or a player outside a room.</summary>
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

    public void Spend(HookScope scope, Window process, long ticks)
    {
        var now = Stopwatch.GetTimestamp();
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
        // Rooms and players come and go. Forgetting the windows only gives everyone a fresh budget once.
        if (windows.Count > MostTracked) {
            windows.Clear();
        }

        return windows.GetOrAdd(id, _ => new());
    }

    /// <summary>The time spent in the current stretch of time. A new stretch starts with nothing spent.</summary>
    internal sealed class Window
    {
        private long _started;
        private long _spent;

        public bool Allows(long now, long length, long budget)
        {
            Roll(now, length);

            return Volatile.Read(ref _spent) < budget;
        }

        public void Spend(long now, long length, long ticks)
        {
            Roll(now, length);
            Interlocked.Add(ref _spent, ticks);
        }

        private void Roll(long now, long length)
        {
            var started = Volatile.Read(ref _started);

            if (now - started >= length && Interlocked.CompareExchange(ref _started, now, started) == started) {
                Volatile.Write(ref _spent, 0);
            }
        }
    }
}
