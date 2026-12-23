# Friends

A plugin can check whether two players are friends, and it can show the friend list of a player in categories. Both need SDK 1.7.

## Check a friendship

<!-- sample: docs/plugins/authors/samples/Guide/Friends.cs#check -->
```csharp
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
```

The answer is `false` when the player who asks is offline. A friendship goes both ways, so ask the player who is online.

## Show friend categories

Habbo's friend list messages carry categories: `MessengerInit` lists them, and each friend has the id of its category. The hotel sends none by itself. A plugin fills them for one player at a time. This example shows two categories at each login and puts the friend with id 43 in the first one:

<!-- sample: docs/plugins/authors/samples/Guide/Friends.cs#show -->
```csharp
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
```

- The hotel keeps the categories until the player logs out. It does not save them. Keep them in your own tables, and show them again after each login, for example in an `IEventHandler<PlayerLoggedIn>`.
- Each call replaces the categories of the call before. The client gets the new list and the friends who moved at once.
- `FriendCategories.None` takes all categories away.
- The categories show in the order of the list. A friend who is not in the dictionary, or who has 0, is in no category.
- A friend id that is not a friend of the player is left out.

The call throws `PluginCallException` with `CallError.Invalid` when a rule is broken. Nothing changes then.

| Rule | Limit |
|---|---|
| Number of categories | at most `FriendCategories.MostCategories` (100) |
| Category id | from 1 up, one id per category |
| Name | 1 to `FriendCategories.LongestName` (50) characters, not only spaces, and no control characters such as a line break |
| Category of a friend | 0, or the id of a category in the list |

It throws with `CallError.NotFound` when the player is offline, and with `CallError.Unavailable` when the friend list of the player is not loaded yet.

## In the fake hotel

`frank.Befriend(ann)` makes two fake players friends of each other, and `frank.Friends` lists the friends. `frank.ShownFriendCategories` is what the friend list of the player shows, with the friends who are not friends left out. The fake checks the same rules as the emulator.
