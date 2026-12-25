namespace Plus.HabboHotel.Items.Wired.Modern.Actions;

/// <summary>How much a costly Wired action may still work out in one room. It fills up again in half a second.</summary>
internal sealed class WiredWorkBudget(TimeProvider clock, int capacity)
{
    private static readonly TimeSpan RefillTime = TimeSpan.FromMilliseconds(500);

    private long _checked = clock.GetTimestamp();
    private double _left = capacity;
    private int _skipped;

    public bool IsSpent
    {
        get
        {
            var now = clock.GetTimestamp();
            _left = Math.Min(_left + capacity * (clock.GetElapsedTime(_checked, now) / RefillTime), capacity);
            _checked = now;

            return _left <= 0;
        }
    }

    public void Spend(int work) => _left -= work;

    /// <summary>Remembers the place of the first furni that had to wait.</summary>
    public void Skip(int index) => _skipped = index;

    public int TakeSkipped()
    {
        var index = _skipped;
        _skipped = 0;

        return index;
    }
}
