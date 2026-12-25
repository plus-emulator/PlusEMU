using System.Collections.Immutable;
using Plus.HabboHotel.Items.Wired.Configuration;

namespace Plus.HabboHotel.Items.Wired.UserEffects;

/// <summary>The fixed rules of Give Effect to User and the two User Has Effect conditions: names, the effect list and the save checks.</summary>
public static class WiredUserEffectRules
{
    public const string Give = "wf_act_give_user_effect";
    public const string Has = "wf_cnd_user_has_effect";
    public const string HasNot = "wf_cnd_not_user_has_effect";

    public const string InvalidEffect = "wiredfurni.error.user_effect.invalid_effect";
    public const string RequireFxFurni = "wiredfurni.error.user_effect.require_fx_furni";

    /// <summary>The effects of the editor's list, in its order. 0 is no effect.</summary>
    public static readonly ImmutableArray<int> Effects =
        [0, 1, 2, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 53, 64, 65, 89, 92, 162, 186, 196, 235, 3, 17, 18];

    public static bool IsBox(string name) => name is Give or Has or HasNot;

    /// <summary>True when the furni gives one fixed effect, so a box can take the effect from it.</summary>
    public static bool GivesEffect(Item item) => item.Definition.EffectId > 0;

    /// <summary>The save in the form it is stored: [effect id, take the effect of the furni 0/1].</summary>
    public static WiredNativeEditorConfiguration Normalize(WiredNativeEditorConfiguration native)
    {
        var p = native.OwnedIntParams;

        return native with
        {
            OwnedIntParams = [p.ElementAtOrDefault(0), p.ElementAtOrDefault(1) != 0 ? 1 : 0],
            Quantifier = native.Quantifier is { } quantifier ? quantifier is 1 or 2 ? quantifier : 0 : null
        };
    }

    /// <summary>
    /// The key a save is refused with, or null. An effect id must be in the list, and picked furni must all give an effect.
    /// Only the chosen option is checked.
    /// </summary>
    public static string? SaveRefusal(string name, WiredNativeEditorConfiguration native, Func<uint, Item?> find)
    {
        if (!IsBox(name)) {
            return null;
        }

        if (native.Delay is { } delay && !WiredConfigurationLimits.IsEditorDelay(delay)) {
            return WiredConfigurationLimits.DelayKey;
        }

        var p = Normalize(native).OwnedIntParams;

        if (p[1] == 0) {
            return Effects.Contains(p[0]) ? null : InvalidEffect;
        }

        return native.FurniSourceTypes is [WiredSources.Selected]
            && (native.PrimaryItems.IsEmpty || !native.PrimaryItems.All(pick => find(pick.ItemId) is { } item && GivesEffect(item)))
                ? RequireFxFurni : null;
    }
}
