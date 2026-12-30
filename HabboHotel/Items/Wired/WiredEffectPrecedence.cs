using Plus.HabboHotel.Items.Wired.Configuration;

namespace Plus.HabboHotel.Items.Wired;

/// <summary>The order rules between effect types of one firing that runs without Execute in Order.</summary>
internal static class WiredEffectPrecedence
{
    private const string AdjustClockDecrease = "wf_act_adjust_clock:decrease";
    private const string AdjustClockSet = "wf_act_adjust_clock:set";

    // Without Execute in Order, effects of one firing run neither by height nor by placement or box code. With both heights, toggle_state and rel_mov run before match_to_sshot,
    // and change_var_val and toggle_state run before show_message. Every other pair keeps the per-firing order.
    private static readonly Dictionary<string, string[]> DefaultRunsAfter = new()
    {
        ["wf_act_match_to_sshot"] = ["wf_act_toggle_state", "wf_act_rel_mov"],
        ["wf_act_show_message"] = ["wf_act_change_var_val", "wf_act_toggle_state"],
        // Control Clock (Start) and Give Score To Team in one stack give the score in the game they start, with the give above or below the clock; a score given with no game running is lost.
        ["wf_act_give_score"] = ["wf_act_control_clock"],
        ["wf_act_give_score_tm"] = ["wf_act_control_clock"],
        // An Adjust Clock Decrease runs after the Increase, and a Set after both, of the same firing, whatever the box order. Two Sets still run in a random order.
        [AdjustClockDecrease] = ["wf_act_adjust_clock"],
        [AdjustClockSet] = ["wf_act_adjust_clock", AdjustClockDecrease],
        // A Remove Variable runs after a Give Variable of the same variable, whatever the box order.
        ["wf_act_remove_var"] = ["wf_act_give_var"],
        // A Give Variable or Change Variable Value that reads the state or the rotation of a furni reads the new value when a Toggle State or Move and Rotate of the same firing changes it,
        // whatever the box order. The same holds for the x of a user moved by User To Furni and the x of a furni moved by Furni To User.
        ["wf_act_give_var"] = ["wf_act_toggle_state", "wf_act_move_rotate", "wf_act_user_to_furni", "wf_act_furni_to_user"],
        ["wf_act_change_var_val"] = ["wf_act_toggle_state", "wf_act_move_rotate", "wf_act_user_to_furni", "wf_act_furni_to_user"],
        // A User To Furni sends its WiredMovements after the state update of a Toggle State and the ObjectUpdate of a Move and Rotate of the same firing, whatever the box order.
        ["wf_act_user_to_furni"] = ["wf_act_toggle_state", "wf_act_move_rotate"]
    };

    /// <summary>
    /// Updates the ranks in place. <paramref name="ranks"/> holds the run position of each effect, by effect index.
    /// Each constrained effect moves just behind the last effect it must follow; all other effects keep their relative order.
    /// </summary>
    public static void Apply((IWiredItem Box, long Delay)[] effects, int[] ranks)
    {
        if (effects.Length == 1) {
            ranks[0] = 0;

            return;
        }

        var order = Enumerable.Range(0, effects.Length).OrderBy(index => ranks[index]).ToList();
        var keys = Array.ConvertAll(effects, effect => KeyOf(effect.Box));

        // A move can break a pair settled before it (Remove after Give, then Give after Toggle State), so the pass repeats until nothing moves.
        for (var pass = 0; pass < effects.Length; pass++) {
            var moved = false;

            foreach (var later in order.ToArray()) {
                if (!DefaultRunsAfter.TryGetValue(keys[later], out var earlier)) {
                    continue;
                }

                var last = order.FindLastIndex(index => earlier.Contains(keys[index]));
                var at = order.IndexOf(later);

                if (last > at) {
                    order.RemoveAt(at);
                    order.Insert(last, later);
                    moved = true;
                }
            }

            if (!moved) {
                break;
            }
        }

        for (var position = 0; position < order.Count; position++) {
            ranks[order[position]] = position;
        }
    }

    /// <summary>The name the order rules know a box by: its canonical name, with the Decrease and Set of an Adjust Clock kept apart. Empty for an unknown box.</summary>
    public static string KeyOf(IWiredItem box) => box is IWiredConfiguredItem configured
        ? configured.Descriptor.CanonicalName == "wf_act_adjust_clock" && configured.Configuration.IntParams is [var operation, ..] && operation is 1 or 2
            ? operation == 1 ? AdjustClockDecrease : AdjustClockSet
            : configured.Descriptor.CanonicalName
        : WiredBoxRegistry.TryGetByLegacyType(box.Type, out var descriptor) ? descriptor.CanonicalName : "";
}
