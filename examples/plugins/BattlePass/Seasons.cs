using Plus.Plugin;

namespace Examples.BattlePass;

[Table("seasons")]
public sealed class Season
{
    [Key]
    public int Id { get; set; }

    [MaxLength(64)]
    public string Name { get; set; } = "";

    public DateTime StartsAt { get; set; }

    [Index]
    public DateTime EndsAt { get; set; }
}

[Table("tiers")]
public sealed class Tier
{
    [Key(0)]
    [Index]
    public int SeasonId { get; set; }

    [Key(1)]
    public int Level { get; set; }

    public long XpNeeded { get; set; }
}

public enum PassTrack
{
    Free,
    Gold,
}

public enum RewardKind
{
    Credits,
    Duckets,
    Diamonds,
    Furni,
    Badge,
}

[Table("rewards")]
public sealed class Reward
{
    [Key(0)]
    [Index]
    public int SeasonId { get; set; }

    [Key(1)]
    public int Level { get; set; }

    /// <summary>The number of the reward in its tier. It is unique over both tracks of the tier.</summary>
    [Key(2)]
    public int Slot { get; set; }

    /// <summary>A row of an older version has no track and counts as free.</summary>
    public PassTrack Track { get; set; }

    public RewardKind Kind { get; set; }
    public int Amount { get; set; }
    public int FurniDefinitionId { get; set; }

    [MaxLength(32)]
    public string Badge { get; set; } = "";
}

/// <summary>The season that runs now, with its tiers and rewards. It runs on the plugin's queue only.</summary>
public sealed class SeasonCatalog(IStorage storage, IFurniDirectory furni, IPluginLog log)
{
    private const int MostTiers = 200;
    private const int SeasonsAhead = 20;

    public Season? Current { get; private set; }
    public IReadOnlyList<Tier> Tiers { get; private set; } = [];
    public IReadOnlyList<Reward> Rewards { get; private set; } = [];

    /// <summary>The season and its tiers, without the prices. The prices are settings, so they are added at each send.</summary>
    public SeasonMessage Message { get; private set; } = SeasonMessage.None;

    /// <summary>The current season while it has not ended. The clock notices an end only once a minute.</summary>
    public Season? Running => Current is { } season && season.EndsAt > DateTime.UtcNow ? season : null;

    public async ValueTask LoadAsync()
    {
        var now = DateTime.UtcNow;
        var next = await storage.Table<Season>().RangeAsync(season => season.EndsAt, now, DateTime.MaxValue, SeasonsAhead);
        Current = next.FirstOrDefault(season => season.StartsAt <= now);

        if (Current == null) {
            (Tiers, Rewards, Message) = ([], [], SeasonMessage.None);

            return;
        }

        var tiers = await storage.Table<Tier>().WhereAsync(tier => tier.SeasonId, Current.Id, MostTiers);
        var rewards = await storage.Table<Reward>().WhereAsync(reward => reward.SeasonId, Current.Id, MostTiers * 4);
        Tiers = tiers.OrderBy(tier => tier.Level).ToList();
        Rewards = rewards.OrderBy(reward => reward.Slot).ToList();
        Message = new SeasonMessage(Current.Id, Current.Name, Current.StartsAt, Current.EndsAt, await TierViewsAsync(), Price.Off, Price.Off);
    }

    public Tier? TierAt(int level) => Tiers.FirstOrDefault(tier => tier.Level == level);

    public int LevelFor(long xp) => Tiers.LastOrDefault(tier => tier.XpNeeded <= xp)?.Level ?? 0;

    public IEnumerable<Reward> RewardsOf(int level, PassTrack track) => Rewards.Where(reward => reward.Level == level && reward.Track == track);

    private async ValueTask<IReadOnlyList<TierView>> TierViewsAsync()
    {
        var views = new List<TierView>();

        foreach (var tier in Tiers) {
            views.Add(new TierView(tier.Level, tier.XpNeeded, await RewardViewsAsync(tier.Level, PassTrack.Free), await RewardViewsAsync(tier.Level, PassTrack.Gold)));
        }

        return views;
    }

    private async ValueTask<IReadOnlyList<RewardView>> RewardViewsAsync(int level, PassTrack track)
    {
        var views = new List<RewardView>();

        foreach (var reward in RewardsOf(level, track)) {
            var definition = reward.Kind == RewardKind.Furni ? await furni.FindAsync(reward.FurniDefinitionId) : null;
            views.Add(new RewardView(reward.Kind.ToString(), reward.Amount, definition?.ClientId ?? 0, definition?.Kind == FurniKind.Wall, reward.Badge));
        }

        return views;
    }
}

/// <summary>Notices when a season ends or a new one starts, and tells the players.</summary>
[Schedule("00:01:00")]
public sealed class SeasonClock(SeasonCatalog catalog, Progress progress, IPlayers players, IPluginLog log, ITexts<BattlePassTexts> texts)
    : IScheduledJob
{
    public async ValueTask RunAsync(CancellationToken cancellation)
    {
        var ended = catalog.Current;
        await catalog.LoadAsync();

        if (catalog.Current?.Id == ended?.Id) {
            return;
        }

        log.Info($"The season is now {catalog.Current?.Name ?? "none"}.");

        foreach (var player in players.Online) {
            if (ended != null) {
                await player.BubbleAsync(string.Format(texts.Value.SeasonEnded, ended.Name));
            }

            await progress.SendAllAsync(player);
        }
    }
}

/// <summary>Fills a small season with rewards on both tracks when the hotel has no season, so the example shows something at once.</summary>
public sealed class ExampleSeason(IStorage storage, IFurniDirectory furni, ISettings<BattlePassSettings> settings, IPluginLog log)
{
    private const int SeasonId = 1;
    private static readonly TimeSpan Length = TimeSpan.FromDays(30);

    private static readonly long[] XpNeeded = [20, 50, 90, 140, 200, 270, 350, 440, 540, 650];

    // Rewards that every hotel has. A furni that the hotel does not have becomes credits.
    private static readonly (int Level, PassTrack Track, RewardKind Kind, int Amount, string Name)[] Rewards =
    [
        (1, PassTrack.Free, RewardKind.Credits, 100, ""),
        (1, PassTrack.Gold, RewardKind.Diamonds, 5, ""),
        (2, PassTrack.Free, RewardKind.Duckets, 50, ""),
        (2, PassTrack.Gold, RewardKind.Furni, 1, "throne"),
        (3, PassTrack.Free, RewardKind.Furni, 1, "duck"),
        (3, PassTrack.Gold, RewardKind.Credits, 300, ""),
        (3, PassTrack.Gold, RewardKind.Duckets, 100, ""),
        (4, PassTrack.Free, RewardKind.Credits, 200, ""),
        (4, PassTrack.Gold, RewardKind.Diamonds, 10, ""),
        (5, PassTrack.Free, RewardKind.Badge, 1, "FAN"),
        (5, PassTrack.Gold, RewardKind.Furni, 1, "club_sofa"),
        (6, PassTrack.Free, RewardKind.Duckets, 100, ""),
        (6, PassTrack.Gold, RewardKind.Credits, 500, ""),
        (7, PassTrack.Free, RewardKind.Furni, 1, "plant_pineapple"),
        (7, PassTrack.Gold, RewardKind.Diamonds, 15, ""),
        (8, PassTrack.Free, RewardKind.Credits, 300, ""),
        (8, PassTrack.Gold, RewardKind.Furni, 1, "hc_chr"),
        (9, PassTrack.Free, RewardKind.Diamonds, 5, ""),
        (9, PassTrack.Gold, RewardKind.Credits, 500, ""),
        (9, PassTrack.Gold, RewardKind.Duckets, 300, ""),
        (10, PassTrack.Free, RewardKind.Credits, 500, ""),
        (10, PassTrack.Gold, RewardKind.Badge, 1, "VIP"),
        (10, PassTrack.Gold, RewardKind.Diamonds, 25, ""),
    ];

    public async ValueTask FillWhenEmptyAsync()
    {
        if (!settings.Value.ExampleSeason || await storage.Table<Season>().CountAsync() > 0) {
            return;
        }

        var now = DateTime.UtcNow;
        await storage.TransactionAsync(async tables =>
        {
            await tables.Table<Season>().UpsertAsync(new Season { Id = SeasonId, Name = "Season 1", StartsAt = now.AddMinutes(-1), EndsAt = now.Add(Length) });

            for (var level = 1; level <= XpNeeded.Length; level++) {
                await tables.Table<Tier>().UpsertAsync(new Tier { SeasonId = SeasonId, Level = level, XpNeeded = XpNeeded[level - 1] });
            }

            for (var slot = 0; slot < Rewards.Length; slot++) {
                await tables.Table<Reward>().UpsertAsync(await RewardAsync(slot, Rewards[slot]));
            }
        });
        log.Info($"The hotel had no battle pass season, so the example season with {XpNeeded.Length} tiers was added.");
    }

    private async ValueTask<Reward> RewardAsync(int slot, (int Level, PassTrack Track, RewardKind Kind, int Amount, string Name) given)
    {
        var reward = new Reward { SeasonId = SeasonId, Level = given.Level, Slot = slot, Track = given.Track, Kind = given.Kind, Amount = given.Amount };

        if (given.Kind == RewardKind.Badge) {
            reward.Badge = given.Name;
        }
        else if (given.Kind == RewardKind.Furni) {
            if (await furni.FindAsync(given.Name) is { } definition) {
                reward.FurniDefinitionId = definition.Id;
            }
            else {
                log.Warning($"The hotel has no furni {given.Name}, so the example season gives credits instead.");
                (reward.Kind, reward.Amount) = (RewardKind.Credits, 250);
            }
        }

        return reward;
    }
}
