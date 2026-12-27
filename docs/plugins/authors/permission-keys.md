# Permission keys

A permission key is a right that the owner gives to ranks, such as `guide.vip`. A key can also carry a number per rank, such as the size of a reward bonus.

## Declare a key

A plugin reads only keys that it declared. Keep every key in one class, `Permissions`, as a `const string` field with `[PermissionKey]`. The value of the field is the key:

<!-- sample: docs/plugins/authors/samples/Guide/Permissions.cs#keys -->
```csharp
/// <summary>Every permission key of the plugin. Code names the field, never the text, so a typo does not compile.</summary>
public static class Permissions
{
    [PermissionKey(Description = "Gets a larger reward")]
    public const string Vip = "guide.vip";

    [PermissionKey(Description = "Extra credits per reward", HasNumber = true)]
    public const string RewardBonus = "guide.reward_bonus";

    [PermissionKey(Description = "Walks without the click limit")]
    public const string FastWalk = "guide.fast_walk";

    [PermissionKey(Description = "Enters the rooms for VIPs")]
    public const string VipRooms = "guide.vip_rooms";

    /// <summary>A command names its key in <see cref="CommandAttribute.Permission"/>, which declares it.</summary>
    public const string Give = "guide.give";

    public const string CopyRoom = "guide.copy_room";

    public const string Catalog = "guide.catalog";
}
```

Code names the field, never the text. So a typo in a key does not compile:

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

- `HasNumber = true` marks a key that carries a number.
- The `Permission` of a [command](commands.md) declares its key on its own. Name the field there too: `Permission = Permissions.Give`.
- `[PermissionKey("guide.vip")]` on a class still works, but it is deprecated. Move the key to a `const string` field.
- A key has 1 to 64 characters.
- A key that starts with the plugin id and a dot, such as `guide.vip`, is the plugin's own. The emulator adds it to the keys of the hotel when the plugin starts.
- A plugin may also declare a key of the hotel, to read it.

## Read a key

- `player.Has(Permissions.Vip)` is true when the player's rank has the key.
- `player.Number(Permissions.RewardBonus, 0)` is the number of the player's rank, or the fallback.

Both are local reads, so a hook may use them. A key that the plugin did not declare throws `InvalidOperationException`.

## What the owner does

The owner gives a key to a rank like any other key of the hotel: a row in `role_permissions` for a key, and a row in `role_limits` for a number. Then the owner reloads the ranks with `:update permissions`. The plugin gets the new rights of the players who are online, without a restart.

## Test a key

In the fake hotel, `player.Grant(key)` gives a key to the player's rank and `player.SetNumber(key, number)` sets a number. See the test in [Giving and taking](rewards.md).
