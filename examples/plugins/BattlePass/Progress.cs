using Plus.Plugin;

namespace Examples.BattlePass;

public sealed class Progress(SeasonCatalog catalog, IStorage storage, IClientMessages messages, ITexts<BattlePassTexts> texts, ISettings<BattlePassSettings> settings)
{
    private const int MostClaims = 1000;

    public PassProgress Of(IPlayer player)
    {
        var progress = player.Data<PassProgress>();
        var seasonId = catalog.Current?.Id ?? 0;

        if (progress.SeasonId != seasonId) {
            progress.SeasonId = seasonId;
            progress.Xp = 0;
        }

        return progress;
    }

    public ValueTask AddXpAsync(IPlayer player, long amount) =>
        catalog.Running == null || amount <= 0 ? ValueTask.CompletedTask : RaiseXpAsync(player, Of(player).Xp + amount);

    /// <summary>Sets the XP of the player to at least this amount, and tells the player.</summary>
    public async ValueTask RaiseXpAsync(IPlayer player, long xp)
    {
        var progress = Of(player);
        var before = catalog.LevelFor(progress.Xp);
        progress.Xp = Math.Max(progress.Xp, xp);
        var after = catalog.LevelFor(progress.Xp);

        // The client part shows the progress and a new tier itself. A player without it gets the new tier as a bubble.
        if (messages.IsReady(player)) {
            await SendStateAsync(player);
        }
        else if (after > before) {
            await player.BubbleAsync(string.Format(texts.Value.TierReached, after));
        }
    }

    public async ValueTask<bool> HasGoldPassAsync(PlayerId playerId, int seasonId) =>
        seasonId > 0 && await storage.Table<GoldPass>().GetAsync(playerId, seasonId) != null;

    public Price GoldPassPrice => new(settings.Value.GoldPassCurrency, Math.Max(0, settings.Value.GoldPassPrice));

    public Price LevelPrice => new(settings.Value.LevelCurrency, Math.Max(0, settings.Value.LevelPrice));

    public async ValueTask SendAllAsync(IPlayer player)
    {
        var season = catalog.Message;
        await messages.SendAsync(player, season.Id == 0 ? season : season with { GoldPass = GoldPassPrice, Level = LevelPrice });
        await SendStateAsync(player);
    }

    public async ValueTask SendStateAsync(IPlayer player)
    {
        var progress = Of(player);
        var free = await storage.Table<Claim>().WhereAsync(claim => claim.PlayerId, player.Id, MostClaims);
        var gold = await storage.Table<GoldClaim>().WhereAsync(claim => claim.PlayerId, player.Id, MostClaims);
        var state = new StateMessage(
            progress.SeasonId,
            progress.Xp,
            catalog.LevelFor(progress.Xp),
            await HasGoldPassAsync(player.Id, progress.SeasonId),
            free.Where(claim => claim.SeasonId == progress.SeasonId).Select(claim => claim.Level).Order().ToList(),
            gold.Where(claim => claim.SeasonId == progress.SeasonId).Select(claim => claim.Level).Order().ToList());
        await messages.SendAsync(player, state);
    }
}

public sealed class XpFromEvents(Progress progress, ISettings<BattlePassSettings> settings)
    : IEventHandler<PlayerChatted>, IEventHandler<AchievementUnlocked>, IEventHandler<GameScoreChanged>
{
    public ValueTask HandleAsync(PlayerChatted e, EventContext context) => progress.AddXpAsync(e.Player, settings.Value.XpPerChat);

    public ValueTask HandleAsync(AchievementUnlocked e, EventContext context) => progress.AddXpAsync(e.Player, settings.Value.XpPerAchievement);

    public ValueTask HandleAsync(GameScoreChanged e, EventContext context) =>
        e.Player == null ? ValueTask.CompletedTask : progress.AddXpAsync(e.Player, settings.Value.XpPerGameScore);
}

[Schedule("00:01:00")]
public sealed class XpForTimeInRoom(Progress progress, IPlayers players, ISettings<BattlePassSettings> settings, IPluginLog log) : IScheduledJob
{
    public async ValueTask RunAsync(CancellationToken cancellation)
    {
        foreach (var player in players.Online.Where(player => player.RoomId != null && !player.IsIdle)) {
            await progress.AddXpAsync(player, settings.Value.XpPerMinuteInRoom);
        }
    }
}

[Command("givepassxp", Description = "Gives battle pass XP to a player who is online", Permission = "battlepass.staff")]
public sealed class GivePassXpCommand(Progress progress, IPlayers players, ITexts<BattlePassTexts> texts) : ICommand<GivePassXpCommand.Arguments>
{
    public sealed record Arguments(string Name, int Amount);

    public async ValueTask ExecuteAsync(CommandContext context, Arguments arguments)
    {
        if (players.Find(arguments.Name) is not { } player) {
            context.Reply(string.Format(texts.Value.NotOnline, arguments.Name));

            return;
        }

        await progress.AddXpAsync(player, arguments.Amount);
        context.Reply(string.Format(texts.Value.XpGiven, player.Name, arguments.Amount));
    }
}
