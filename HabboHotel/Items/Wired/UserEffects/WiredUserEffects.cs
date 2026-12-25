using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Rooms;

namespace Plus.HabboHotel.Items.Wired.UserEffects;

/// <summary>Give Effect to User, and the effects the two conditions look for.</summary>
internal static class WiredUserEffects
{
    /// <summary>The effect of the list, or the effects of the furni.</summary>
    public static int[] Of(WiredConfiguration config, Func<Item[]> furni) => config.IntParams[1] == 0
        ? [config.IntParams[0]]
        : [.. furni().Where(WiredUserEffectRules.GivesEffect).Select(item => item.Definition.EffectId)];

    // Several furni give one of their effects, the same one to every user.
    public static bool Give(WiredConfiguration config, Func<Item[]> furni, RoomUser[] users, Random random)
    {
        var effects = Of(config, furni);

        if (effects.Length == 0) {
            return false;
        }

        var effect = effects[random.Next(effects.Length)];

        foreach (var user in users) {
            user.SetWiredEffect(effect);
        }

        return users.Length > 0;
    }
}
