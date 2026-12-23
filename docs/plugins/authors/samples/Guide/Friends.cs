using Plus.Plugin;

namespace Guide;

#region check
[Command("isfriend", Description = "Tells you whether a player is your friend")]
public sealed class IsFriendCommand(IPlayers players) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        if (context.Arguments.Count == 0 || await players.ProfileAsync(context.Arguments[0]) is not { } other) {
            context.Reply("Name a player.");

            return;
        }

        context.Reply(await context.Player.IsFriendAsync(other.Id) ? $"{other.Name} is your friend." : $"{other.Name} is not your friend.");
    }
}
#endregion

#region show
public sealed class SchoolFriends : IEventHandler<PlayerLoggedIn>
{
    public async ValueTask HandleAsync(PlayerLoggedIn e, EventContext context)
    {
        var ann = new PlayerId(43);

        await e.Player.ShowFriendCategoriesAsync(new(
            [new FriendCategory(1, "School"), new FriendCategory(2, "Work")],
            new Dictionary<PlayerId, int> { [ann] = 1 }));
    }
}
#endregion
