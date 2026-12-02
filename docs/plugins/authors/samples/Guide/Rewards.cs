using Plus.Plugin;

namespace Guide;

#region grants
[PermissionKey("guide.vip", Description = "Gets a larger reward")]
[PermissionKey("guide.reward_bonus", Description = "Extra credits per reward", HasNumber = true)]
public sealed class AchievementReward(IPlayers players, IPluginLog log) : IEventHandler<AchievementUnlocked>
{
    public async ValueTask HandleAsync(AchievementUnlocked e, EventContext context)
    {
        var credits = (e.Player.Has("guide.vip") ? 20 : 10) + e.Player.Number("guide.reward_bonus", 0);

        // The key names the player and the reward, so the hotel pays it only once, also after a restart.
        var key = $"achievement:{e.Player.Id}:{e.Achievement}:{e.Level}";
        var result = await players.Actions.GiveCurrencyAsync(e.Player.Id, Currency.Credits, credits, key);

        if (result == GrantResult.Done) {
            await e.Player.WhisperAsync($"You got {credits} credits for {e.Achievement}.");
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
