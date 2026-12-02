# Permission keys

A permission key is a right that the owner gives to ranks, such as `guide.vip`. A key can also carry a number per rank, such as the size of a reward bonus.

## Declare a key

A plugin reads only keys that it declared. Declare a key with `[PermissionKey]` on any class of the plugin:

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

- `HasNumber = true` marks a key that carries a number.
- The `Permission` of a [command](commands.md) declares its key on its own.
- A key has 1 to 64 characters.
- A key that starts with the plugin id and a dot, such as `guide.vip`, is the plugin's own. The emulator adds it to the keys of the hotel when the plugin starts.
- A plugin may also declare a key of the hotel, to read it.

## Read a key

- `player.Has("guide.vip")` is true when the player's rank has the key.
- `player.Number("guide.reward_bonus", 0)` is the number of the player's rank, or the fallback.

Both are local reads, so a hook may use them. A key that the plugin did not declare throws `InvalidOperationException`.

## What the owner does

The owner gives a key to a rank like any other key of the hotel: a row in `role_permissions` for a key, and a row in `role_limits` for a number. Then the owner reloads the ranks with `:update permissions`. The plugin gets the new rights of the players who are online, without a restart.

## Test a key

In the fake hotel, `player.Grant(key)` gives a key to the player's rank and `player.SetNumber(key, number)` sets a number. See the test in [Giving and taking](rewards.md).
