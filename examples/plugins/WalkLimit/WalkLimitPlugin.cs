using Plus.Plugin;

namespace Examples.WalkLimit;

public sealed class WalkLimitPlugin : PluginBase;

public static class Permissions
{
    [PermissionKey(Description = "May walk without the limit")]
    public const string Ignore = "walklimit.ignore";
}

[Settings]
public sealed class WalkLimitSettings
{
    public TimeSpan ShortestGap { get; set; } = TimeSpan.FromMilliseconds(100);
}

public sealed class WalkRateLimit(ISettings<WalkLimitSettings> settings) : IHook<PlayerWalkRequested>
{
    public void Handle(PlayerWalkRequested e)
    {
        if (e.SinceLastRequest < settings.Value.ShortestGap && !e.Player.Has(Permissions.Ignore)) {
            e.Cancel();
        }
    }
}
