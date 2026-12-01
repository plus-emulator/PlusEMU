using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;

namespace Examples.BattlePass;

[PermissionKey("battlepass.staff", Description = "May give battle pass XP to players")]
public sealed class BattlePassPlugin : PluginBase
{
    public override void Configure(IPluginBuilder builder)
    {
        builder.Services.AddSingleton<SeasonCatalog>();
        builder.Services.AddSingleton<Progress>();
    }

    public override async ValueTask StartAsync(IPluginContext context, CancellationToken cancellation) =>
        await context.Services.GetRequiredService<SeasonCatalog>().LoadAsync();
}

[Settings]
public sealed class BattlePassSettings
{
    public int XpPerChat { get; set; } = 2;
    public int XpPerMinuteInRoom { get; set; } = 5;
    public int XpPerAchievement { get; set; } = 50;
    public int XpPerGameScore { get; set; } = 10;
}

[Texts]
public sealed class BattlePassTexts
{
    public string TierReached { get; set; } = "You reached tier {0} of the battle pass.";
    public string SeasonEnded { get; set; } = "The battle pass season {0} has ended.";
    public string XpGiven { get; set; } = "{0} got {1} battle pass XP.";
    public string NotOnline { get; set; } = "{0} is not online.";
}

[PlayerData("progress")]
public sealed class PassProgress
{
    [Key]
    public PlayerId PlayerId { get; set; }

    public int SeasonId { get; set; }
    public long Xp { get; set; }
}

[Table("claims")]
public sealed class Claim
{
    [Key]
    [Index]
    public PlayerId PlayerId { get; set; }

    [Key]
    public int SeasonId { get; set; }

    [Key]
    public int Level { get; set; }

    public DateTime ClaimedAt { get; set; }
}
