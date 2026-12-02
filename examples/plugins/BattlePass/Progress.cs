using Plus.Plugin;

namespace Examples.BattlePass;

public sealed class Progress(SeasonCatalog catalog, IStorage storage, IClientMessages messages, ITexts<BattlePassTexts> texts)
{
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

    public async ValueTask AddXpAsync(IPlayer player, long amount)
    {
        if (catalog.Current == null || amount <= 0) {
            return;
        }

        var progress = Of(player);
        var before = catalog.LevelFor(progress.Xp);
        progress.Xp += amount;
        var after = catalog.LevelFor(progress.Xp);

        // The client part shows the progress and a new tier itself. A player without it gets the new tier as a bubble.
        if (messages.IsReady(player)) {
            await SendStateAsync(player);
        }
        else if (after > before) {
            await player.BubbleAsync(string.Format(texts.Value.TierReached, after));
        }
    }

    public async ValueTask SendAllAsync(IPlayer player)
    {
        await messages.SendAsync(player, catalog.Message);
        await SendStateAsync(player);
    }

    public async ValueTask SendStateAsync(IPlayer player)
    {
        var progress = Of(player);
        var claims = await storage.Table<Claim>().WhereAsync(claim => claim.PlayerId, player.Id, 1000);
        var claimed = claims.Where(claim => claim.SeasonId == progress.SeasonId).Select(claim => claim.Level).ToList();
        await messages.SendAsync(player, new StateMessage(progress.SeasonId, progress.Xp, catalog.LevelFor(progress.Xp), false, claimed, []));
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
public sealed class XpForTimeInRoom(Progress progress, IPlayers players, ISettings<BattlePassSettings> settings) : IScheduledJob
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
