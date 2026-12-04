using System.Text.Json;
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
public sealed class SeasonCatalog(IStorage storage, IFurniDirectory furni, TimeProvider clock, IPluginLog log)
{
    private const int MostTiers = 200;
    private const int MostRewards = MostTiers * 4;
    private const int MostFurniPerReward = 100;
    private const int SeasonsAhead = 20;

    private readonly HashSet<string> _warned = [];

    public Season? Current { get; private set; }
    public IReadOnlyList<Tier> Tiers { get; private set; } = [];
    public IReadOnlyList<Reward> Rewards { get; private set; } = [];

    /// <summary>Goes up each time the season or anything that the client shows of it changes.</summary>
    public int Version { get; private set; }

    /// <summary>The season and its tiers, without the prices. The prices are settings, so they are added at each send.</summary>
    public SeasonMessage Message { get; private set; } = SeasonMessage.None;

    /// <summary>The current season while it has not ended. The clock notices an end only once a minute.</summary>
    public Season? Running => Current is { } season && season.EndsAt > clock.GetUtcNow().UtcDateTime ? season : null;

    /// <summary>Reads the season again. True when the season or anything that the client shows of it changed.</summary>
    public async ValueTask<bool> LoadAsync()
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var next = await storage.Table<Season>().RangeAsync(season => season.EndsAt, now, DateTime.MaxValue, SeasonsAhead);

        foreach (var season in next.Where(season => season.Id < 1)) {
            WarnOnce($"The season with the id {season.Id} does not run. A season id is 1 or more.");
        }

        var current = next.FirstOrDefault(season => season.Id > 0 && season.StartsAt <= now);
        var (tiers, rewards, message) = current == null ? ([], [], SeasonMessage.None) : await ReadAsync(current);
        // A record compares its lists by reference, so the JSON texts are compared.
        var changed = JsonSerializer.Serialize(message) != JsonSerializer.Serialize(Message);
        (Current, Tiers, Rewards, Message) = (current, tiers, rewards, message);

        if (changed) {
            Version++;
        }

        return changed;
    }

    public Tier? TierAt(int level) => Tiers.FirstOrDefault(tier => tier.Level == level);

    public Tier? TierAfter(int level) => Tiers.FirstOrDefault(tier => tier.Level > level);

    public int LevelFor(long xp) => Tiers.LastOrDefault(tier => tier.XpNeeded <= xp)?.Level ?? 0;

    public IEnumerable<Reward> RewardsOf(int level, PassTrack track) => Rewards.Where(reward => reward.Level == level && reward.Track == track);

    private async ValueTask<(IReadOnlyList<Tier>, IReadOnlyList<Reward>, SeasonMessage)> ReadAsync(Season season)
    {
        var tiers = await storage.Table<Tier>().WhereAsync(tier => tier.SeasonId, season.Id, MostTiers);
        var rows = await storage.Table<Reward>().WhereAsync(reward => reward.SeasonId, season.Id, MostRewards);

        if (tiers.Count == MostTiers || rows.Count == MostRewards) {
            WarnOnce($"The plugin reads at most {MostTiers} tiers and {MostRewards} rewards of a season. The season {season.Id} may have more.");
        }

        var rewards = new List<(Reward Reward, RewardView View)>();

        foreach (var reward in rows.OrderBy(reward => reward.Slot)) {
            if (await ViewAsync(reward) is { } view) {
                rewards.Add((reward, view));
            }
        }

        IReadOnlyList<RewardView> Views(int level, PassTrack track) =>
            rewards.Where(pair => pair.Reward.Level == level && pair.Reward.Track == track).Select(pair => pair.View).ToList();

        var ordered = tiers.OrderBy(tier => tier.Level).ToList();
        var views = ordered.Select(tier => new TierView(tier.Level, tier.XpNeeded, Views(tier.Level, PassTrack.Free), Views(tier.Level, PassTrack.Gold))).ToList();

        return (ordered, rewards.Select(pair => pair.Reward).ToList(), new SeasonMessage(season.Id, season.Name, season.StartsAt, season.EndsAt, views, Price.Off, Price.Off));
    }

    /// <summary>The reward as the client shows it, or null for a row that the hotel would refuse. Such a row is left out of the season.</summary>
    private async ValueTask<RewardView?> ViewAsync(Reward reward)
    {
        var definition = reward.Kind == RewardKind.Furni ? await furni.FindAsync(reward.FurniDefinitionId) : null;

        if (Problem(reward, definition) is { } problem) {
            WarnOnce($"The reward in slot {reward.Slot} of tier {reward.Level} of season {reward.SeasonId} is left out: {problem}.");

            return null;
        }

        return new RewardView(reward.Kind.ToString(), reward.Amount, definition?.ClientId ?? 0, definition?.Kind == FurniKind.Wall, reward.Badge);
    }

    private static string? Problem(Reward reward, FurniDefinition? definition) => reward.Kind switch
    {
        _ when !Enum.IsDefined(reward.Track) => "the track is not 0 or 1",
        RewardKind.Credits or RewardKind.Duckets or RewardKind.Diamonds => reward.Amount < 1 ? "the amount is below 1" : null,
        RewardKind.Furni when definition == null => "the hotel has no furni with this definition id",
        RewardKind.Furni => reward.Amount is < 1 or > MostFurniPerReward ? $"a furni amount is from 1 to {MostFurniPerReward}" : null,
        RewardKind.Badge => string.IsNullOrWhiteSpace(reward.Badge) ? "the badge code is empty" : null,
        _ => "the kind is not 0 to 4",
    };

    /// <summary>The season is read once a minute, so the same problem is written to the log only once.</summary>
    private void WarnOnce(string warning)
    {
        if (_warned.Add(warning)) {
            log.Warning(warning);
        }
    }
}

/// <summary>Notices when a season ends, a new one starts or the running one changes, and tells the players.</summary>
[Schedule("00:01:00")]
public sealed class SeasonClock(SeasonCatalog catalog, Progress progress, IPlayers players, IPluginLog log, ITexts<BattlePassTexts> texts)
    : IScheduledJob
{
    public async ValueTask RunAsync(CancellationToken cancellation)
    {
        var before = catalog.Current;

        if (!await catalog.LoadAsync()) {
            return;
        }

        var newSeason = before?.Id != catalog.Current?.Id;
        var ended = newSeason && before != null ? texts.Value.SeasonEnded.Format(new { season = before.Name }) : "";

        if (newSeason) {
            log.Info($"The season is now {catalog.Current?.Name ?? "none"}.");
        }

        await Tell.EachAsync(players.Online, log, async player =>
        {
            await Tell.BubbleAsync(player, ended);
            await progress.SendAllAsync(player);
        });
    }
}

/// <summary>Fills a small season with rewards on both tracks when the hotel has no season, so the example shows something at once.</summary>
public sealed class ExampleSeason(IStorage storage, IFurniDirectory furni, ISettings<BattlePassSettings> settings, TimeProvider clock, IPluginLog log)
{
    private static readonly DateTime FirstId = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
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

    private int _lastId;

    public async ValueTask FillWhenEmptyAsync()
    {
        if (!settings.Value.ExampleSeason || await storage.Table<Season>().CountAsync() > 0) {
            return;
        }

        // The id counts the seconds since 2020, and it is above the id of the last example season.
        // So it is new every time, also after the owner deleted the rows of an old season.
        var now = clock.GetUtcNow().UtcDateTime;
        var id = _lastId = Math.Max((int)(now - FirstId).TotalSeconds, _lastId + 1);
        await storage.TransactionAsync(async tables =>
        {
            await tables.Table<Season>().UpsertAsync(new Season { Id = id, Name = "Season 1", StartsAt = now.AddMinutes(-1), EndsAt = now.Add(Length) });

            for (var level = 1; level <= XpNeeded.Length; level++) {
                await tables.Table<Tier>().UpsertAsync(new Tier { SeasonId = id, Level = level, XpNeeded = XpNeeded[level - 1] });
            }

            for (var slot = 0; slot < Rewards.Length; slot++) {
                await tables.Table<Reward>().UpsertAsync(await RewardAsync(id, slot, Rewards[slot]));
            }
        });
        log.Info($"The hotel had no battle pass season, so the example season {id} with {XpNeeded.Length} tiers was added.");
    }

    private async ValueTask<Reward> RewardAsync(int seasonId, int slot, (int Level, PassTrack Track, RewardKind Kind, int Amount, string Name) given)
    {
        var reward = new Reward { SeasonId = seasonId, Level = given.Level, Slot = slot, Track = given.Track, Kind = given.Kind, Amount = given.Amount };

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
