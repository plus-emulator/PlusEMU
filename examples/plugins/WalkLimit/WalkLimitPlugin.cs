using Plus.Plugin;

namespace Examples.WalkLimit;

[PermissionKey("walklimit.ignore", Description = "May walk without the limit")]
public sealed class WalkLimitPlugin : PluginBase;

[Settings]
public sealed class WalkLimitSettings
{
    public TimeSpan ShortestGap { get; set; } = TimeSpan.FromMilliseconds(100);
}

public sealed class WalkRateLimit(ISettings<WalkLimitSettings> settings) : IHook<PlayerWalkRequested>
{
    public void Handle(PlayerWalkRequested e)
    {
        if (e.SinceLastRequest < settings.Value.ShortestGap && !e.Player.Has("walklimit.ignore")) {
            e.Cancel();
        }
    }
}
