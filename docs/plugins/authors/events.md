# Events

An event tells the plugin that something happened in the hotel, such as a login. Implement `IEventHandler<TEvent>`. The handler runs on the plugin's queue after the event, so it can make calls. It cannot stop or change what happened. To do that, use a [hook](hooks.md).

<!-- sample: docs/plugins/authors/samples/Guide/Events.cs#events -->
```csharp
public sealed class Welcome(IPlayers players) : IEventHandler<PlayerLoggedIn>, IEventHandler<PlayerEnteredRoom>
{
    public async ValueTask HandleAsync(PlayerLoggedIn e, EventContext context) =>
        await e.Player.BubbleAsync($"Welcome, {e.Player.Name}. Players online: {players.Online.Count}.");

    public async ValueTask HandleAsync(PlayerEnteredRoom e, EventContext context)
    {
        if (e.Room.OwnerId == e.Player.Id) {
            await e.Player.WhisperAsync($"Welcome home to {e.Room.Name}.");
        }
    }
}
```

## The events

| Event | When |
|---|---|
| `PlayerLoggedIn` | A player logged in. The player is in no room yet, so a whisper does not arrive. Use `BubbleAsync` or `AlertAsync`. |
| `PlayerLoggedOut` | A player logged out. |
| `PlayerEnteredRoom` | A player entered a room. `Room` has the id, name and owner. |
| `PlayerLeftRoom` | A player left a room. |
| `PlayerChatted` | A player said a line in a room, after the hooks. `Text` is what the room saw. `Target` is the player who got a whisper. See [Who a whisper is for](#who-a-whisper-is-for). `HeardBy` has the players who got the line. See [Who heard a line](#who-heard-a-line). |
| `PlayerStepped` | A player stepped from one tile to the next. |
| `FurniPlaced`, `FurniMoved`, `FurniRotated`, `FurniPickedUp`, `FurniUsed` | A player did this with a furni in a room. |
| `PurchaseCompleted` | A player bought something in the catalogue. |
| `TradeCompleted` | Two players finished a trade. |
| `AchievementUnlocked` | A player reached a level of an achievement. |
| `GameScoreChanged` | The score of a team in a room game changed. |
| `RoomLoaded` | A room was loaded. |
| `BallScored` | A ball went into a goal. It comes for every ball of the hotel, also for balls of other plugins. `Player` is the player who kicked it, when the plugin knows the player as online. See [Furniture from plugins](furniture.md#balls). |
| `ClientPartReady` | The client part of this plugin is ready for a player. See [Messages to the client part](client-messages.md). |

## Who a whisper is for

`PlayerChatted.Target` is the player who got a whisper:

<!-- sample: docs/plugins/authors/samples/Guide/Events.cs#whisper -->
```csharp
public sealed class ThanksInAWhisper : IEventHandler<PlayerChatted>
{
    public async ValueTask HandleAsync(PlayerChatted e, EventContext context)
    {
        if (e.Target is { } target && e.Text.Contains("thank you", StringComparison.OrdinalIgnoreCase)) {
            await target.BubbleAsync($"{e.Player.Name} thanked you.");
        }
    }
}
```

`Target` is null for a talk and a shout. It is also null for a whisper in two cases:

- The other player ignores the sender. That player did not see the line, so do not show it to them.
- The plugin does not know the other player as online, for example because the player just logged out.

It needs SDK 1.9, so a plugin that uses it needs `"sdk": "1.9"` in `plugin.json`.

In the fake hotel, `WhisperAsync(player, target, text)` sends a whisper with a target:

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#whisper -->
```csharp
[Fact]
public async Task AThankYouInAWhisperReachesItsTarget()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>(options => options.Settings["daily_gift"] = "false");
    var frank = await hotel.LoginAsync("Frank");
    var ann = await hotel.LoginAsync("Ann");
    await hotel.EnterRoomAsync(frank, Lobby);
    await hotel.EnterRoomAsync(ann, Lobby);

    await hotel.WhisperAsync(frank, ann, "Thank you!");

    Assert.Equal("Frank thanked you.", ann.Bubbles[^1].Text);
}
```

## Who heard a line

`PlayerChatted.HeardBy` has the ids of the players the hotel sent the line to. Not everyone in the room hears each line. When a plugin reacts to a line for the room, send the reaction only to the players in `HeardBy`:

<!-- sample: docs/plugins/authors/samples/Guide/Events.cs#heard-by -->
```csharp
public sealed class DiceRoll(IPlayers players) : IEventHandler<PlayerChatted>
{
    public async ValueTask HandleAsync(PlayerChatted e, EventContext context)
    {
        if (!e.Text.Equals("roll", StringComparison.OrdinalIgnoreCase)) {
            return;
        }

        var roll = Random.Shared.Next(1, 7);

        foreach (var id in e.HeardBy) {
            if (players.Find(id) is { } hearer) {
                await hearer.WhisperAsync($"{e.Player.Name} rolled {roll}.");
            }
        }
    }
}
```

- For a talk and a shout, these players are not in `HeardBy`: a player who ignores the speaker, a player outside the chat distance of the room, and a player for whom a Wired box hides the line.
- A line in a tent is heard only by players in the same tent.
- A whisper is heard by the sender and by the player who got it. When that player ignores the sender, only the sender is in `HeardBy`.
- Staff can get a copy of a whisper or of a line in a tent. A copy does not count, so these staff members are not in `HeardBy`.
- Bots and pets are never in `HeardBy`.
- `HeardBy` has only players who are in the room. A spectator of the room is not in it, also when the spectator sees the line.
- The speaker is in `HeardBy`, unless a Wired box hides the line from the speaker too.

A player in `HeardBy` can log out before the plugin handles the event. `players.Find(id)` is then null.

A player can hide words of a line with their own word filter. `Text` still has these words. See [Words that a player hides](word-filter.md#words-that-a-player-hides).

`HeardBy` needs SDK 1.9 too. See [Testing with the fake hotel](testing.md#who-hears-a-line) for a test.

## Rules

- The emulator sends a plugin only the events that it has a handler for.
- The events of one plugin come in the order in which they happened.
- When the emulator recovers from a crash, your plugin receives `PlayerLoggedIn` again for each player whose session resumes.
- When the plugin restarts, the emulator keeps the events and sends them after the start. Only `PlayerStepped` is different: the emulator drops step events when the plugin is slow or down.
- A handler that throws is a failed handler. The other handlers of the event still run.
- `e.Player` stays up to date. `e.Player.IsOnline` is false after the logout.
- The plugin gets the data rows of a player before the login event. See [Storage and player data](storage.md).

## Test an event

The fake hotel has a step for the main events, such as `LoginAsync`, `EnterRoomAsync` and `SayAsync`. Send any other event with `PublishAsync`:

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#grants -->
```csharp
[Fact]
public async Task AnAchievementIsPaidOnce()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
    var frank = (await hotel.LoginAsync("Frank")).Grant(Permissions.Vip).SetNumber(Permissions.RewardBonus, 5);

    await hotel.PublishAsync(new AchievementUnlocked(frank, "ACH_Login", 2));
    await hotel.PublishAsync(new AchievementUnlocked(frank, "ACH_Login", 2));

    Assert.Equal(25, frank.Wallet[Currency.Credits]);
    Assert.Single(frank.Bubbles, bubble => bubble.Text == "You got 25 credits for ACH_Login.");
}
```
