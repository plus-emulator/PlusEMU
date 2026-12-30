namespace Plus.HabboHotel.Rooms;

public partial class RoomItemHandling
{
    // Placements may overlap. Only deletion needs exclusive access.
    private const int Deleting = -1;
    private int _placements;

    private bool IsDeleting => Volatile.Read(ref _placements) == Deleting;

    internal bool TryBeginDeletion()
    {
        lock (_payloadGate) {
            return !_room.MDisposed && _payloadTransfers.Count == 0 && _pendingHighscores.Count == 0
                && Interlocked.CompareExchange(ref _placements, Deleting, 0) == 0;
        }
    }

    internal void CancelDeletion() => Volatile.Write(ref _placements, 0);

    internal Placement BeginPlacement()
    {
        var count = Volatile.Read(ref _placements);

        while (count != Deleting) {
            var previous = Interlocked.CompareExchange(ref _placements, count + 1, count);

            if (previous == count) {
                return new(this);
            }

            count = previous;
        }

        return default;
    }

    internal readonly struct Placement(RoomItemHandling? handler) : IDisposable
    {
        internal bool Allowed => handler != null;

        public void Dispose()
        {
            if (handler != null) {
                Interlocked.Decrement(ref handler._placements);
            }
        }
    }
}
