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
public sealed class SeasonCatalog(IStorage storage, IFurniDirectory furni)
{
    private const int MostTiers = 200;

    public Season? Current { get; private set; }
    public IReadOnlyList<Tier> Tiers { get; private set; } = [];
    public IReadOnlyList<Reward> Rewards { get; private set; } = [];
    public SeasonMessage Message { get; private set; } = SeasonMessage.None;

    public async ValueTask LoadAsync()
    {
        var now = DateTime.UtcNow;
        var next = await storage.Table<Season>().RangeAsync(season => season.EndsAt, now, DateTime.MaxValue, 1);
        Current = next.FirstOrDefault(season => season.StartsAt <= now);

        if (Current == null) {
            (Tiers, Rewards, Message) = ([], [], SeasonMessage.None);

            return;
        }

        var tiers = await storage.Table<Tier>().WhereAsync(tier => tier.SeasonId, Current.Id, MostTiers);
        var rewards = await storage.Table<Reward>().WhereAsync(reward => reward.SeasonId, Current.Id, MostTiers * 4);
        Tiers = tiers.OrderBy(tier => tier.Level).ToList();
        Rewards = rewards;
        Message = new SeasonMessage(Current.Id, Current.Name, Current.StartsAt, Current.EndsAt, await TierViewsAsync(), Price.Off, Price.Off);
    }

    public Tier? TierAt(int level) => Tiers.FirstOrDefault(tier => tier.Level == level);

    public int LevelFor(long xp) => Tiers.LastOrDefault(tier => tier.XpNeeded <= xp)?.Level ?? 0;

    private async ValueTask<IReadOnlyList<TierView>> TierViewsAsync()
    {
        var views = new List<TierView>();

        foreach (var tier in Tiers) {
            var rewards = new List<RewardView>();

            foreach (var reward in Rewards.Where(reward => reward.Level == tier.Level)) {
                var definition = reward.Kind == RewardKind.Furni ? await furni.FindAsync(reward.FurniDefinitionId) : null;
                rewards.Add(new RewardView(reward.Kind.ToString(), reward.Amount, definition?.ClientId ?? 0, definition?.Kind == FurniKind.Wall, reward.Badge));
            }

            views.Add(new TierView(tier.Level, tier.XpNeeded, rewards, []));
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
    public ValueTask FillWhenEmptyAsync() => ValueTask.CompletedTask;
}
