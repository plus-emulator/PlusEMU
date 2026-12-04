using Plus.Plugin;

namespace Examples.BattlePass;

/// <summary>
/// The progress of the players. The state of each online player is kept in memory, so an XP gain reads no table.
/// It runs on the plugin's queue only, so one call at a time changes the memory.
/// </summary>
public sealed class Progress(SeasonCatalog catalog, IStorage storage, IClientMessages messages, ITexts<BattlePassTexts> texts, ISettings<BattlePassSettings> settings)
{
    private readonly Dictionary<PlayerId, (int SeasonVersion, StateMessage State)> _states = [];

    /// <summary>The currency types that the hotel can take: -1 credits, 0 duckets, 5 diamonds and 103 points of the week.</summary>
    public static readonly IReadOnlySet<int> HotelCurrencies = new HashSet<int> { -1, 0, 5, 103 };

    /// <summary>The price of the gold pass now. A currency that the hotel does not have means that it is not for sale.</summary>
    public Price GoldPassPrice
    {
        get
        {
            var value = settings.Value;

            return PriceOf(value.GoldPassCurrency, value.GoldPassPrice);
        }
    }

    public Price LevelPrice
    {
        get
        {
            var value = settings.Value;

            return PriceOf(value.LevelCurrency, value.LevelPrice);
        }
    }

    /// <summary>The XP of the player in a season. Each season keeps its own XP, so a season that runs again goes on where it stopped.</summary>
    public async ValueTask<long> XpAsync(IPlayer player, int seasonId)
    {
        if (seasonId < 1) {
            return 0;
        }

        if (await storage.Table<SeasonXp>().GetAsync(player.Id, seasonId) is { } row) {
            return row.Xp;
        }

        // An older version of the plugin kept the XP of one season in player data.
        var old = player.Data<PassProgress>();

        return old.SeasonId == seasonId ? old.Xp : 0;
    }

    /// <summary>Adds XP in the running season. False when nothing was added: no season runs, or the amount is not above 0.</summary>
    public async ValueTask<bool> AddXpAsync(IPlayer player, long amount)
    {
        if (catalog.Running is not { } season || amount <= 0) {
            return false;
        }

        var before = (await StateAsync(player)).Xp;
        await StoreXpAsync(player, season.Id, before, before + amount);

        return true;
    }

    /// <summary>Sets the XP of the player in a season to at least this amount, and tells the player.</summary>
    public async ValueTask RaiseXpAsync(IPlayer player, int seasonId, long xp)
    {
        var before = await XpAsync(player, seasonId);
        await StoreXpAsync(player, seasonId, before, Math.Max(before, xp));
    }

    public async ValueTask<bool> HasGoldPassAsync(PlayerId playerId, int seasonId) =>
        seasonId > 0 && await storage.Table<GoldPass>().GetAsync(playerId, seasonId) != null;

    public async ValueTask SendAllAsync(IPlayer player)
    {
        await SendSeasonAsync(player);
        await SendStateAsync(player);
    }

    public ValueTask SendSeasonAsync(IPlayer player)
    {
        var season = catalog.Message;

        return messages.SendAsync(player, season.Id == 0 ? season : season with { GoldPass = GoldPassPrice, Level = LevelPrice });
    }

    public async ValueTask SendStateAsync(IPlayer player) => await messages.SendAsync(player, await StateAsync(player));

    /// <summary>Call it after a claim or a gold pass is stored, and at logout. The next use reads the state from the tables.</summary>
    public void Forget(PlayerId playerId) => _states.Remove(playerId);

    private static Price PriceOf(int currency, int amount) => HotelCurrencies.Contains(currency) ? new Price(currency, Math.Max(0, amount)) : Price.Off;

    /// <summary>The state from memory. It is read from the tables the first time, and again after a change of the season or its tiers.</summary>
    private async ValueTask<StateMessage> StateAsync(IPlayer player)
    {
        if (_states.TryGetValue(player.Id, out var known) && known.SeasonVersion == catalog.Version) {
            return known.State;
        }

        var seasonId = catalog.Current?.Id ?? 0;
        var xp = await XpAsync(player, seasonId);
        var state = new StateMessage(seasonId, xp, catalog.LevelFor(xp), await HasGoldPassAsync(player.Id, seasonId), await ClaimedAsync<Claim>(player.Id, seasonId, claim => claim.Level),
            await ClaimedAsync<GoldClaim>(player.Id, seasonId, claim => claim.Level));
        _states[player.Id] = (catalog.Version, state);

        return state;
    }

    private async ValueTask StoreXpAsync(IPlayer player, int seasonId, long before, long after)
    {
        await storage.Table<SeasonXp>().UpsertAsync(new SeasonXp { PlayerId = player.Id, SeasonId = seasonId, Xp = after });

        if (_states.TryGetValue(player.Id, out var known) && known.State.SeasonId == seasonId) {
            _states[player.Id] = known with { State = known.State with { Xp = after, Level = catalog.LevelFor(after) } };
        }

        // The client part shows the progress and a new tier itself. A player without it gets the new tier as a bubble.
        if (messages.IsReady(player)) {
            await SendStateAsync(player);
        }
        else if (catalog.LevelFor(after) > catalog.LevelFor(before)) {
            await Tell.BubbleAsync(player, texts.Value.TierReached.Format(new { level = catalog.LevelFor(after) }));
        }
    }

    /// <summary>The claimed tiers of a season. It asks for the tiers of that season only, so the claims of old seasons never push them out.</summary>
    private async ValueTask<IReadOnlyList<int>> ClaimedAsync<TClaim>(PlayerId playerId, int seasonId, Func<TClaim, int> level) where TClaim : class, new()
    {
        if (seasonId < 1 || catalog.Tiers.Count == 0) {
            return [];
        }

        var keys = catalog.Tiers.Select(tier => (object)new object[] { playerId, seasonId, tier.Level }).ToList();
        var claims = await storage.Table<TClaim>().GetManyAsync(keys);

        return claims.Select(level).Order().ToList();
    }
}

/// <summary>Telling a player is never a reason to stop the work for other players.</summary>
public static class Tell
{
    /// <summary>An empty text switches the bubble off.</summary>
    public static ValueTask BubbleAsync(IPlayer player, string text) => text.Length == 0 ? ValueTask.CompletedTask : player.BubbleAsync(text);

    /// <summary>
    /// Runs the work for each player. The list of a job does not change while the job runs, so a player in it may have left.
    /// A call for that player throws, and the other players still get their turn.
    /// </summary>
    public static async ValueTask EachAsync(IEnumerable<IPlayer> players, IPluginLog log, Func<IPlayer, ValueTask> work)
    {
        foreach (var player in players.Where(player => player.IsOnline)) {
            try {
                await work(player);
            }
            catch (PluginCallException e) {
                log.Debug($"Skipped {player.Name}: {e.Message}");
            }
        }
    }
}

public sealed class XpFromEvents(Progress progress, ISettings<BattlePassSettings> settings)
    : IEventHandler<PlayerChatted>, IEventHandler<AchievementUnlocked>, IEventHandler<GameScoreChanged>
{
    public async ValueTask HandleAsync(PlayerChatted e, EventContext context) => await progress.AddXpAsync(e.Player, settings.Value.XpPerChat);

    public async ValueTask HandleAsync(AchievementUnlocked e, EventContext context) => await progress.AddXpAsync(e.Player, settings.Value.XpPerAchievement);

    public async ValueTask HandleAsync(GameScoreChanged e, EventContext context)
    {
        if (e.Player != null) {
            await progress.AddXpAsync(e.Player, settings.Value.XpPerGameScore);
        }
    }
}

[Schedule("00:01:00")]
public sealed class XpForTimeInRoom(Progress progress, IPlayers players, ISettings<BattlePassSettings> settings, IPluginLog log) : IScheduledJob
{
    public async ValueTask RunAsync(CancellationToken cancellation)
    {
        var xp = settings.Value.XpPerMinuteInRoom;
        await Tell.EachAsync(players.Online.Where(player => player.RoomId != null && !player.IsIdle), log, async player => await progress.AddXpAsync(player, xp));
    }
}

[Command("givepassxp", Description = "Gives battle pass XP to a player who is online", Permission = "battlepass.staff")]
public sealed class GivePassXpCommand(Progress progress, IPlayers players, ITexts<BattlePassTexts> texts) : ICommand<GivePassXpCommand.Arguments>
{
    public sealed record Arguments(string Name, int Amount);

    public async ValueTask ExecuteAsync(CommandContext context, Arguments arguments)
    {
        if (arguments.Amount <= 0) {
            context.Reply(texts.Value.XpUsage);

            return;
        }

        if (players.Find(arguments.Name) is not { } player) {
            context.Reply(texts.Value.NotOnline.Format(new { player = arguments.Name }));

            return;
        }

        context.Reply(await progress.AddXpAsync(player, arguments.Amount) ? texts.Value.XpGiven.Format(new { player = player.Name, xp = arguments.Amount }) : texts.Value.NoSeason);
    }
}
