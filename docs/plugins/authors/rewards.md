# Giving and taking

A plugin can give and take currencies, give furni, and give and take badges. These calls are in `IPlayers.Actions`. They work for a player who is online and for a player who is offline.

Each of these calls needs a once-only key. The emulator does the work for a key only once. A second call with the same key changes nothing and answers `GrantResult.AlreadyDone`.

<!-- sample: docs/plugins/authors/samples/Guide/Rewards.cs#grants -->
```csharp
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

The emulator saves the key and the reward together. If the hotel refuses the call, it leaves the key free and the call throws `PluginCallException`. If you lose the reply, retry with the same key.

- `TakeCurrencyAsync` when the player has too little: `CallError.Invalid`.
- A player who does not exist: `CallError.NotFound`.

## The calls

| Call | Rule |
|---|---|
| `GiveCurrencyAsync`, `TakeCurrencyAsync` | An amount above 0. The currency is any currency of the hotel: `Currency.Credits`, `Currency.Duckets`, `Currency.Diamonds`, or `new Currency(type)` for another activity point type, such as `103` for the points of the week or the number of a seasonal currency. A number below -1 is refused with `CallError.Invalid`. Other currencies than credits, duckets, diamonds and points of the week need SDK 1.3. |
| `GiveFurniAsync` | A furniture definition id that the hotel gives, and 1 to 100 furni. |
| `GiveBadgeAsync`, `TakeBadgeAsync` | A badge code of 1 to 35 characters. `GiveBadgeAsync` needs a badge that the hotel has. |

`IPlayers.Actions` has more calls without a key: `SetLookAsync`, `SetMottoAsync`, `GiveEffectAsync`, `ShowEffectAsync`, `KickAsync`, `MuteAsync` and `BanAsync`. Look, motto, effect and kick need the player online. A kick also needs the player in a room: it takes the player out of the room and shows the reason as an alert. The emulator checks the values as it checks those of a player, for example a motto of at most 38 characters.

The owner sees every gift, take, delete, kick, mute and ban in the log category `Plugin.Audit`, with the plugin id and the key.

## Delete furni from the inventory

`DeleteFurniAsync` deletes furni from the inventory of a player, as when the player deletes them. It needs no key: a furni that is gone cannot be deleted twice.

- It names 1 to 500 different furni ids, such as the ids that the client part of the plugin got from the inventory. Another list: `CallError.Invalid`.
- It deletes all of them or none. It answers false when one of them is not in the player's own inventory, for example because it is in a room or belongs to another player, or while the player trades.
- It also answers false when one of them is a Wired chest that still holds furni. The player must take the furni out first.
- A Wired chest that holds only coins pays its coins into the wallet of the player, as when the player clears the inventory.
- The player must be online: `CallError.NotFound` otherwise. The inventory of the player shows the change at once.
- It needs SDK 1.8, so the plugin needs `"sdk": "1.8"` in `plugin.json`.

In the fake hotel, `FakePlayer.AddInventoryFurni(definitionId, amount)` puts furni with an id in the inventory and returns the ids. `FakePlayer.InventoryFurni` shows which are left, and `FakePlayer.IsTrading` makes the player trade.

## Show an effect in the room

`GiveEffectAsync` puts an effect in the effect inventory of the player. `ShowEffectAsync` shows an effect on the avatar in the room now, as the Wired effect "give effect" does. Every player in the room sees it. The effect inventory does not change.

- The effect id is from 0 to 99,999. 0 takes the effect off.
- The effect ends when the avatar leaves the room.
- A player who is not online: `CallError.NotFound`. A player who is online but in no room: `CallError.Invalid`.
- It needs SDK 1.3, so the plugin needs `"sdk": "1.3"` in `plugin.json`.

<!-- sample: docs/plugins/authors/samples/Guide/Rewards.cs#show-effect -->
```csharp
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
```

In the fake hotel, `FakePlayer.ShownEffect` is the effect that the avatar shows. When the player stands in a fake room, the avatar of the player in `FakeRoom.Avatars` gets the effect too, so a room snapshot shows it:

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#show-effect -->
```csharp
[Fact]
public async Task GlowShowsAnEffectInTheRoomAndTakesItOff()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
    var frank = await hotel.LoginAsync("Frank");
    await hotel.EnterRoomAsync(frank, Lobby);

    await hotel.SayAsync(frank, ":glow");
    Assert.Equal(4, frank.ShownEffect);

    await hotel.SayAsync(frank, ":glow off");
    Assert.Equal(0, frank.ShownEffect);
}
```

## Test a reward

In the fake hotel, a player has a `Wallet`, `Badges` and `Furni`. A test can fill them before a step and read them after it. The fake hotel does not know which badges and furni the hotel has, so it gives any badge and any furni:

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
