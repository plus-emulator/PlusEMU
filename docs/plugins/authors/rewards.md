# Giving and taking

A plugin can give and take currencies, give furni, and give and take badges. These calls are in `IPlayers.Actions`. They work for a player who is online and for a player who is offline.

Each of these calls needs a once-only key. The emulator does the work for a key only once. A second call with the same key changes nothing and answers `GrantResult.AlreadyDone`.

<!-- sample: docs/plugins/authors/samples/Guide/Rewards.cs#grants -->
```csharp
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
```

## Why the key matters

A plugin can see the same event twice, for example after a restart. Without the key, it would pay a reward twice. With the key, the second call answers `AlreadyDone`, and the plugin can finish its own work.

- Put everything that makes the reward unique into the key: the player id, what the reward is for, and the level. For example `achievement:42:ACH_Login:2`.
- A key counts for the whole plugin, not for one player. So a reward per player needs the player id in its key.
- The emulator keeps a key for 90 days. `OnceKey.Forever(...)` keeps it for ever, for a reward that a player gets once per account:

<!-- sample: docs/plugins/authors/samples/Guide/Rewards.cs#badge -->
```csharp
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
```

## When the hotel refuses

The emulator takes the key first. When the hotel then refuses, it gives the key back, and the call throws `PluginCallException`. The plugin can try again with the same key. For example:

- `TakeCurrencyAsync` when the player has too little: `CallError.Invalid`.
- A player who does not exist: `CallError.NotFound`.

## The calls

| Call | Rule |
|---|---|
| `GiveCurrencyAsync`, `TakeCurrencyAsync` | An amount above 0. The currency is `Currency.Credits`, `Currency.Duckets`, `Currency.Diamonds`, or `new Currency(103)` for the points of the week. |
| `GiveFurniAsync` | A furniture definition id that the hotel gives, and 1 to 100 furni. |
| `GiveBadgeAsync`, `TakeBadgeAsync` | A badge code of 1 to 35 characters. `GiveBadgeAsync` needs a badge that the hotel has. |

`IPlayers.Actions` has more calls without a key: `SetLookAsync`, `SetMottoAsync`, `GiveEffectAsync`, `KickAsync`, `MuteAsync` and `BanAsync`. Look, motto, effect and kick need the player online. A kick also needs the player in a room: it takes the player out of the room and shows the reason as an alert. The emulator checks the values as it checks those of a player, for example a motto of at most 38 characters.

The owner sees every gift, take, kick, mute and ban in the log category `Plugin.Audit`, with the plugin id and the key.

## Test a reward

In the fake hotel, a player has a `Wallet`, `Badges` and `Furni`. A test can fill them before a step and read them after it. The fake hotel does not know which badges and furni the hotel has, so it gives any badge and any furni:

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#grants -->
```csharp
[Fact]
public async Task AnAchievementIsPaidOnce()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
    var frank = (await hotel.LoginAsync("Frank")).Grant("guide.vip").SetNumber("guide.reward_bonus", 5);

    await hotel.PublishAsync(new AchievementUnlocked(frank, "ACH_Login", 2));
    await hotel.PublishAsync(new AchievementUnlocked(frank, "ACH_Login", 2));

    Assert.Equal(25, frank.Wallet[Currency.Credits]);
    Assert.Single(frank.Whispers, "You got 25 credits for ACH_Login.");
}
```
