namespace Plus.HabboHotel.Rooms.PathFinding;

public static class RoomOwnerScope
{
    [ThreadStatic]
    private static Scope? _current;

    public static Room? CurrentOwner => _current?.Room;

    public static bool IsOwner(Room room) => ReferenceEquals(CurrentOwner, room);

    // Ownership is synchronous. A task started inside the scope must still post its commands.
    public static IDisposable Enter(Room room) => Enter(room, Timeout.InfiniteTimeSpan);

    /// <exception cref="RoomBusyException">The room did not come free in time.</exception>
    internal static IDisposable Enter(Room room, TimeSpan timeout)
    {
        var scope = new Scope(room, _current);

        if (!Monitor.TryEnter(room.NavigationSync, timeout)) {
            throw new RoomBusyException(room.Id);
        }

        _current = scope;

        return scope;
    }

    private sealed class Scope(Room room, Scope? previous) : IDisposable
    {
        public Room Room { get; } = room;
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) {
                return;
            }

            if (!ReferenceEquals(_current, this)) {
                throw new InvalidOperationException("Release room ownership in reverse order on the acquiring thread.");
            }

            _current = previous;
            _disposed = true;
            Monitor.Exit(Room.NavigationSync);
        }
    }
}
