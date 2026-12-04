using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;

namespace Examples.BattlePass;

public sealed class BattlePassPlugin : PluginBase
{
    public override void Configure(IPluginBuilder builder)
    {
        builder.Services.AddSingleton<SeasonCatalog>();
        builder.Services.AddSingleton<Progress>();
        builder.Services.AddSingleton<GoldPasses>();
        builder.Services.AddSingleton<PassShop>();
        builder.Services.AddSingleton<ExampleSeason>();
        builder.Services.AddSingleton<PriceWatch>();
    }

    public override async ValueTask StartAsync(IPluginContext context, CancellationToken cancellation)
    {
        await context.Services.GetRequiredService<ExampleSeason>().FillWhenEmptyAsync();
        await context.Services.GetRequiredService<SeasonCatalog>().LoadAsync();
        context.Services.GetRequiredService<PriceWatch>().Start();
    }
}

/// <summary>A currency is a type number: -1 credits, 0 duckets, 5 diamonds or 103 points of the week. The hotel takes no other type, so a price in another type is not for sale.</summary>
[Settings]
public sealed class BattlePassSettings
{
    public int XpPerChat { get; set; } = 2;
    public int XpPerMinuteInRoom { get; set; } = 5;
    public int XpPerAchievement { get; set; } = 50;
    public int XpPerGameScore { get; set; } = 10;

    /// <summary>The price of the gold pass in the client. 0 means it is not sold in the client.</summary>
    public int GoldPassPrice { get; set; } = 25;
    public int GoldPassCurrency { get; set; } = 5;

    /// <summary>The price of the next tier. 0 switches level up off.</summary>
    public int LevelPrice { get; set; } = 5;
    public int LevelCurrency { get; set; } = 5;

    /// <summary>Fills a small example season when the hotel has no season at all.</summary>
    public bool ExampleSeason { get; set; } = true;
}

[Texts]
public sealed class BattlePassTexts
{
    public string TierReached { get; set; } = "You reached tier {level} of the battle pass.";
    public string SeasonEnded { get; set; } = "The battle pass season {season} has ended.";
    public string XpGiven { get; set; } = "{player} got {xp} battle pass XP.";
    public string XpUsage { get; set; } = "Use :givepassxp <name> <amount> with an amount of 1 or more.";
    public string NotOnline { get; set; } = "{player} is not online.";
    public string GoldPassReceived { get; set; } = "You have the gold pass of the battle pass now.";
    public string GoldPassGiven { get; set; } = "{player} has the gold pass now.";
    public string GoldPassAlready { get; set; } = "{player} has the gold pass already.";
    public string NoSeason { get; set; } = "No season of the battle pass runs now.";
    public string UnknownPlayer { get; set; } = "There is no player with the name {player}.";
}

/// <summary>The XP of one season, as an older version of the plugin kept it. The XP of a season is in <see cref="SeasonXp"/> now.</summary>
[PlayerData("progress")]
public sealed class PassProgress
{
    public PlayerId PlayerId { get; set; }

    public int SeasonId { get; set; }
    public long Xp { get; set; }
}

/// <summary>The XP of a player in one season. A table row is stored at once, so a bought level is never lost in a crash.</summary>
[Table("xp")]
public sealed class SeasonXp
{
    [Key(0)]
    [Index]
    public PlayerId PlayerId { get; set; }

    [Key(1)]
    public int SeasonId { get; set; }

    public long Xp { get; set; }
}

/// <summary>A claimed tier of the free track.</summary>
[Table("claims")]
public sealed class Claim
{
    [Key(0)]
    [Index]
    public PlayerId PlayerId { get; set; }

    [Key(1)]
    public int SeasonId { get; set; }

    [Key(2)]
    public int Level { get; set; }

    public DateTime ClaimedAt { get; set; }
}

/// <summary>A claimed tier of the gold track.</summary>
[Table("gold_claims")]
public sealed class GoldClaim
{
    [Key(0)]
    [Index]
    public PlayerId PlayerId { get; set; }

    [Key(1)]
    public int SeasonId { get; set; }

    [Key(2)]
    public int Level { get; set; }

    public DateTime ClaimedAt { get; set; }
}

public enum PassSource
{
    Bought,
    Staff,
    Website,
}

/// <summary>The gold pass of a player for one season. A table row is stored at once, so a gold pass is never lost in a crash.</summary>
[Table("gold_passes")]
public sealed class GoldPass
{
    [Key(0)]
    [Index]
    public PlayerId PlayerId { get; set; }

    [Key(1)]
    public int SeasonId { get; set; }

    public PassSource Source { get; set; }
    public DateTime GivenAt { get; set; }
}
