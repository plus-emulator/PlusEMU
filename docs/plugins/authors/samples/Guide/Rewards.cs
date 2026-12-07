using Plus.Plugin;

namespace Guide;

#region grants
public sealed class AchievementReward(IPlayers players, IPluginLog log) : IEventHandler<AchievementUnlocked>
{
    public async ValueTask HandleAsync(AchievementUnlocked e, EventContext context)
    {
        var credits = (e.Player.Has(Permissions.Vip) ? 20 : 10) + e.Player.Number(Permissions.RewardBonus, 0);

        // The key names the player and the reward, so the hotel pays it only once, also after a restart.
        var key = $"achievement:{e.Player.Id}:{e.Achievement}:{e.Level}";
        var result = await players.Actions.GiveCurrencyAsync(e.Player.Id, Currency.Credits, credits, key);

        if (result == GrantResult.Done) {
            await e.Player.BubbleAsync($"You got {credits} credits for {e.Achievement}.");
        }
        else {
            log.Debug($"The reward {key} was paid before.");
        }
    }
}
#endregion

#region badge
[Command("firstvisit", Description = "Gives you the badge of the first visit")]
public sealed class FirstVisitCommand(IPlayers players) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        // A key that is kept for ever: this badge exists once per account.
        var result = await players.Actions.GiveBadgeAsync(context.Player.Id, "GUIDE1", OnceKey.Forever($"first-visit:{context.Player.Id}"));
        context.Reply(result == GrantResult.Done ? "Here is your badge." : "You have this badge already.");
    }
}
#endregion

#region show-effect
[Command("glow", Description = "Shows a glow on your avatar, or takes it off with :glow off")]
public sealed class GlowCommand(IPlayers players) : ICommand
{
    private const int Glow = 4;

    public async ValueTask ExecuteAsync(CommandContext context)
    {
        // 0 takes the effect off. The effect also ends when the player leaves the room.
        var effect = context.Arguments is ["off", ..] ? 0 : Glow;
        await players.Actions.ShowEffectAsync(context.Player.Id, effect);
    }
}
#endregion
