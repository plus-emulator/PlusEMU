using Plus.Plugin;

namespace Guide;

#region classes
[Settings]
public sealed class GuideSettings
{
    public int PointsPerDay { get; set; } = 10;
    public bool DailyGift { get; set; } = true;
    public TimeSpan TopListEvery { get; set; } = TimeSpan.FromHours(1);
    public int BallKickPower { get; set; } = 6;
}

[Texts]
public sealed class GuideTexts
{
    public string DailyGift { get; set; } = "Here are your {points} points for today, {player}.";
    public string TopTitle { get; set; } = "The players with the most points";
}
#endregion

#region read
public sealed class DailyGift(Points points, ISettings<GuideSettings> settings, ITexts<GuideTexts> texts, TimeProvider clock, IPluginLog log)
    : IEventHandler<PlayerLoggedIn>
{
    public async ValueTask HandleAsync(PlayerLoggedIn e, EventContext context)
    {
        var day = clock.GetUtcNow().ToString("yyyy-MM-dd");

        if (!settings.Value.DailyGift || e.Player.Data<Visits>().LastDay == day) {
            return;
        }

        e.Player.Data<Visits>().LastDay = day;
        await points.AddAsync(e.Player.Id, settings.Value.PointsPerDay);
        await e.Player.WhisperAsync(texts.Value.DailyGift.Format(new { points = settings.Value.PointsPerDay, player = e.Player.Name }));
        log.Info($"{e.Player.Name} got the daily gift.");
    }
}
#endregion
