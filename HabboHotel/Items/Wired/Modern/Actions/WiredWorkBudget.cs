namespace Plus.HabboHotel.Items.Wired.Modern.Actions;

/// <summary>How much a costly Wired action may still work out in one room. It is full again every half second.</summary>
internal sealed class WiredWorkBudget(TimeProvider clock, int perWindow)
{
    private static readonly TimeSpan Window = TimeSpan.FromMilliseconds(500);

    private long _opened = clock.GetTimestamp();
    private int _spent;

    public bool IsSpent
    {
        get
        {
            if (clock.GetElapsedTime(_opened) >= Window) {
                (_opened, _spent) = (clock.GetTimestamp(), 0);
            }

            return _spent >= perWindow;
        }
    }

    public void Spend(int work) => _spent += work;
}
