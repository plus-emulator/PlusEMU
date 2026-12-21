using System.Runtime.CompilerServices;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Items.Wired.Configuration;

/// <summary>
/// Keeps one trigger, one condition and one action save per 200 ms slot for each session.
/// The slots sit on a fixed grid of Unix time, so a refused save does not move them.
/// </summary>
internal sealed class WiredSaveRateLimit(TimeProvider clock)
{
    private const long SlotMilliseconds = 200;

    private readonly ConditionalWeakTable<GameClient, Dictionary<WiredBoxCategory, long>> _lastSlots = new();

    private static int? NoticeType(WiredBoxCategory envelope) => envelope switch {
        WiredBoxCategory.Trigger => 3050,
        WiredBoxCategory.Action => 3051,
        WiredBoxCategory.Condition => 3052,
        _ => null
    };

    /// <summary>The save type number for the header 75 notice when the save is refused, otherwise null.</summary>
    public int? Refuse(GameClient session, WiredBoxCategory envelope)
    {
        if (NoticeType(envelope) is not { } noticeType) {
            return null;
        }

        var slot = clock.GetUtcNow().ToUnixTimeMilliseconds() / SlotMilliseconds;
        var lastSlots = _lastSlots.GetOrCreateValue(session);

        lock (lastSlots) {
            if (lastSlots.TryGetValue(envelope, out var last) && last == slot) {
                return noticeType;
            }

            lastSlots[envelope] = slot;

            return null;
        }
    }
}
