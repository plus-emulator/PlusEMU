using System.Runtime.CompilerServices;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Campaigns;

/// <summary>Answers one request of a session per interval and drops the ones between.</summary>
internal sealed class RequestPace(TimeProvider clock, TimeSpan interval)
{
    private readonly ConditionalWeakTable<GameClient, StrongBox<DateTimeOffset>> _last = new();

    public bool Refuse(GameClient session)
    {
        var now = clock.GetUtcNow();
        var last = _last.GetValue(session, _ => new(DateTimeOffset.MinValue));

        lock (last) {
            if (now - last.Value < interval) {
                return true;
            }

            last.Value = now;

            return false;
        }
    }
}
