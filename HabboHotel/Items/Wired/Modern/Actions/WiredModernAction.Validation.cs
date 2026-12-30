using System.Collections.Immutable;
using System.Globalization;
using Plus.HabboHotel.Items.Wired.Configuration;

namespace Plus.HabboHotel.Items.Wired.Modern.Actions;

public sealed partial class WiredModernAction
{
    public override bool TryValidateConfiguration(WiredConfiguration proposed, out WiredConfiguration validated, out string error)
    {
        // A mapped action has exactly one model: its bound native record. Unmapped names keep their runtime validator.
        if (WiredNativeEditorProjection.Supports(Descriptor.CanonicalName)) {
            if (!WiredNativeEditorProjection.IsBound(Item.Id, Descriptor, proposed)) {
                validated = proposed;
                error = "Invalid native editor authority.";

                return false;
            }

            return WiredNativeEditorProjection.TryValidateRuntime(Item, Descriptor, proposed, out validated, out error);
        }

        return TryValidateLegacyConfiguration(proposed, out validated, out error);
    }

    private bool TryValidateLegacyConfiguration(WiredConfiguration proposed, out WiredConfiguration validated, out string error)
    {
        var name = Descriptor.CanonicalName;

        if (name == "wf_act_give_reward") {
            return WiredRewards.TryValidate(proposed, out validated, out error);
        }

        if (name == "wf_act_teleport_to_room") {
            return WiredRoomForwarding.TryValidate(proposed, out validated, out error);
        }

        if (WiredBotActions.Names.Contains(name)) {
            return WiredBotActions.TryValidate(name, proposed, out validated, out error);
        }

        if (WiredMovementActions.Names.Contains(name)) {
            return WiredMovementConfiguration.TryValidate(name, proposed, out validated, out error);
        }

        validated = proposed;
        error = "Invalid action configuration.";

        if (!WiredLegacyProtocol.IsWithinLimits(proposed)) {
            return false;
        }

        var p = proposed.IntParams;
        bool F(int i) => p[i] is 0 or 100 or 200 or 201;
        bool U(int i) => p[i] is 0 or 10 or 11 or 200 or 201;
        var furni = ImmutableDictionary.CreateBuilder<string, int>();
        var users = ImmutableDictionary.CreateBuilder<string, int>();
        var secondary = proposed.SecondarySelectedItems;

        switch (name) {
            case "wf_act_join_team":
                if (p.Length != 4 || p[0] is < 0 or > 2 || p[1] is < 1 or > 4 || !U(2) || p[3] is < 0 or > 2) {
                    return false;
                }

                users["users"] = p[2];
                break;
            case "wf_act_leave_team":
            case "wf_act_kick_user":
                if (p.Length != 1 || !U(0)) {
                    return false;
                }

                users["users"] = p[0];
                break;
            case "wf_act_give_score":
            case "wf_act_give_score_tm":
                var newScoreShape = name == "wf_act_give_score" ? 4 : 5;

                if (p.Length != 3 && p.Length != newScoreShape || p[0] is < 1 or > 1000 || p[1] is < 0 or > 1
                    || (name == "wf_act_give_score" ? !U(2) : p[2] is < 1 or > 4)
                    || p.Length == newScoreShape && (p[^1] is < 0 or > 10 || name == "wf_act_give_score_tm" && !U(3))) {
                    return false;
                }

                if (p.Length == newScoreShape) {
                    proposed = proposed with { ScoreQuotaPerGame = p[^1] == 0 ? null : p[^1] };
                }

                if (name == "wf_act_give_score") {
                    users["users"] = p[2];
                }
                else if (p.Length == 5) {
                    users["users"] = p[3];
                }

                break;
            case "wf_act_mute_triggerer":
                if (p.Length != 2 || p[0] is < 0 or > 100000 || !U(1)) {
                    return false;
                }

                users["users"] = p[1];
                break;
            case "wf_act_freeze":
                if (p.Length != 3 || p[0] is not (0 or 218 or 12 or 11 or 53 or 163) || p[1] is < 0 or > 1 || !U(2)) {
                    return false;
                }

                users["users"] = p[2];
                break;
            case "wf_act_unfreeze":
                if (p.Length != 1 || !U(0)) {
                    return false;
                }

                users["users"] = p[0];
                break;
            case "wf_act_chase":
            case "wf_act_flee":
                if (p.Length != 1 || !F(0)) {
                    return false;
                }

                furni["items"] = p[0];
                break;
            case "wf_act_move_to_dir":
                if (p.Length != 4 || p[0] is < 0 or > 7 || p[1] is < 0 or > 6 || !F(2) || p[3] is < 0 or > 1) {
                    return false;
                }

                furni["items"] = p[2];
                break;
            case "wf_act_move_rotate_user":
                if (p.Length != 3 || p[0] is < -1 or > 7 || p[1] is < -1 or > 9 || !U(2)) {
                    return false;
                }

                users["users"] = p[2];
                break;
            case "wf_act_control_clock":
                if (p.Length != 2 || p[0] is < 0 or > 4 || !F(1)) {
                    return false;
                }

                furni["items"] = p[1];
                break;
            case "wf_act_adjust_clock":
                if (p.Length != 4 || p[0] is < 0 or > 2 || !F(1) || p[2] is < 0 or > 99 || p[3] is < 0 or > 119) {
                    return false;
                }

                furni["items"] = p[1];
                break;
            case "wf_act_reset_timers":
                if (p.Length != 0) {
                    return false;
                }

                furni["items"] = 900;
                break;
            case "wf_act_call_stacks":
            case "wf_act_neg_call_stacks":
                if (p.Length != 1 || !F(0)) {
                    return false;
                }

                furni["items"] = p[0];
                break;
            case "wf_act_log":
            case "wf_act_neg_log":
                if (p.Length != 2 || p[0] is < 0 or > 3 || !U(1)) {
                    return false;
                }

                users["users"] = p[1];
                break;
            case "wf_act_show_message":
                if (p.Length is not (3 or 4) || !U(0) || p[1] is < 0 or > 1 || p[2] is < 0 or > 1000
                    || p.Length == 4 && p[3] is < -1 or > 2) {
                    return false;
                }

                users["users"] = p[0];
                break;
            case "wf_act_click_conf":
                if (p.Length != 3 || p[0] is < 0 or > 2 || p[1] is < 0 or > 1 || !U(2)) {
                    return false;
                }

                users["users"] = p[2];
                break;
            case "wf_act_send_signal":
            case "wf_act_neg_send_signal":
                if (p.Length != 6 || p[0] < 0 || !F(1) || !U(2) || p[3] is < 0 or > 1 || p[4] is < 0 or > 1 || p[5] != 0) {
                    return false;
                }

                if (proposed.SelectedItems.Any(id => Instance.GetRoomItemHandler().GetItem(id) is { } receiver
                    && !WiredStackEngine.IsSignalAntenna(receiver))) {
                    error = "wiredfurni.error.require_antenna_furni";

                    return false;
                }

                var ids = ImmutableArray.CreateBuilder<uint>();

                foreach (var token in proposed.Text.Split([';', ',', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
                    if (ids.Count >= 100 || !uint.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id == 0) {
                        return false;
                    }

                    ids.Add(id);
                }

                secondary = ids.Distinct().ToImmutableArray();
                furni["items"] = 100;
                furni["forwarded"] = p[1];
                users["users"] = p[2];
                break;
            default:
                return false;
        }

        validated = proposed with { FurniSources = furni.ToImmutable(), UserSources = users.ToImmutable(), SecondarySelectedItems = secondary };
        error = "";

        return true;
    }
}
