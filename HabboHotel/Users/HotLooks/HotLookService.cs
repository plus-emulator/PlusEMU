using System.Collections.Immutable;
using Plus.Communication.Packets.Outgoing.Avatar;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.HotLooks;

[Singleton]
public interface IHotLookService
{
    /// <summary>Sends the looks of the day, without the names of the players who wear them.</summary>
    void Show(GameClient session, int count);
}

public sealed class HotLookService(IHotLookStore store, ISettingsManager settings, TimeProvider clock) : IHotLookService
{
    private const int MaxLooks = 20;
    private const int DefaultDays = 30;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly Lock _sync = new();
    private ImmutableArray<HotLook> _looks = [];
    private DateTimeOffset _expiresAt;

    public void Show(GameClient session, int count) => session.Send(new HotLooksComposer([.. Current().Take(Math.Clamp(count, 0, MaxLooks))]));

    private ImmutableArray<HotLook> Current()
    {
        lock (_sync) {
            var now = clock.GetUtcNow();

            if (now >= _expiresAt) {
                var days = int.TryParse(settings.GetOptionalValue("avatar.hot_looks.days"), out var value) && value > 0 ? value : DefaultDays;
                _looks = [.. store.MostWorn(now.AddDays(-days), MaxLooks)];
                _expiresAt = now + Lifetime;
            }

            return _looks;
        }
    }
}
