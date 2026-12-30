using System.Collections.Immutable;
using System.Globalization;
using Plus.HabboHotel.Items.Wired.Modern.Actions;

namespace Plus.HabboHotel.Items.Wired.Configuration;

public static partial class WiredNativeEditorProjection
{
    private static bool TryCompileCategory(WiredBoxDescriptor descriptor, WiredNativeEditorConfiguration native,
        out WiredConfiguration runtime) => WiredNativeAuxiliaryEditor.Supports(descriptor.CanonicalName)
        ? WiredNativeAuxiliaryEditor.TryCompile(descriptor.CanonicalName, native, out runtime)
        : descriptor.Category switch
        {
            WiredBoxCategory.Trigger => WiredNativeTriggerEditor.TryCompile(descriptor.CanonicalName, native, out runtime),
            WiredBoxCategory.Action => WiredNativeActionEditor.TryCompile(descriptor.CanonicalName, native, out runtime),
            WiredBoxCategory.Condition => WiredNativeConditionEditor.TryCompile(descriptor.CanonicalName, native, out runtime),
            WiredBoxCategory.Selector => WiredNativeSelectorEditor.TryCompile(descriptor.CanonicalName, native, out runtime),
            _ => Fail(out runtime)
        };

    private static bool Fail(out WiredConfiguration runtime)
    {
        runtime = new();

        return false;
    }

    private static WiredNativeEditorConfiguration? NormalizeEditorSave(WiredBoxDescriptor descriptor, WiredNativeEditorConfiguration native,
        bool storedRow, bool fresh)
    {
        var name = descriptor.CanonicalName;

        if (native.Delay is int delay && !WiredConfigurationLimits.IsEditorDelay(delay)) {
            // A stored row with a longer delay runs with the longest one the editor offers.
            if (!storedRow) {
                return null;
            }

            if (delay > WiredConfigurationLimits.EditorDelayPulses) {
                native = native with { Delay = WiredConfigurationLimits.EditorDelayPulses };
            }
        }

        native = WithoutHotelInt(name, native);

        if (Supports(name)) {
            native = Cinematic.WiredCinematicRules.Normalize(name, native, Metadata(name));
            native = name switch
            {
                UserEffects.WiredUserEffectRules.Give or UserEffects.WiredUserEffectRules.Has or UserEffects.WiredUserEffectRules.HasNot
                    => UserEffects.WiredUserEffectRules.Normalize(native),
                WiredMoveTowards.Box => WiredMoveTowards.Normalize(native),
                Speech.WiredSpeechVisibilityRules.Box => Speech.WiredSpeechVisibilityRules.Normalize(native),
                _ => native
            };
        }

        // These boxes store a save in a normal form instead of refusing most odd values.
        if (Supports(name)) {
            native = WiredEditorStoreRules.PadVariables(name, native, Metadata(name));
            native = WiredEditorStoreRules.EmptyIntsForm(name, native, Metadata(name).OwnedDefaults);
        }

        if (WiredEditorStoreRules.Applies(name) && Supports(name)) {
            native = WiredEditorStoreRules.Normalize(name, native, Metadata(name).OwnedDefaults);

            if (!storedRow && (WiredEditorStoreRules.ChestSlotRefused(name, native)
                || WiredEditorStoreRules.PlaceholderRefusal(name, native, Metadata(name)) is not null)) {
                return null;
            }

            // A new save keeps its text in the stored form; a stored row is read as it is.
            if (!storedRow) {
                native = WiredEditorStoreRules.NormalizeNewSave(name, native);
            }
        }

        // Set Furni Highlight and Set Furni Visibility store their ints in a normal form.
        if (WiredFurniVisualRules.Applies(name) && Supports(name)) {
            native = WiredFurniVisualRules.Normalize(name, native, Metadata(name).OwnedDefaults);

            // Only a new save is held to the values and the delay the editor offers. A stored row keeps loading with the wider bounds
            // it was saved under.
            if (!storedRow && SourceRejectionKey(descriptor, native) is not null) {
                return null;
            }
        }

        // These boxes store a save in a normal form instead of refusing odd values.
        if (WiredConditionStoreRules.Applies(name) && Supports(name)) {
            native = WiredConditionStoreRules.Normalize(name, native, Metadata(name).OwnedDefaults);
        }

        // A text and ints a box does not read are accepted and dropped. Only a new save is
        // fitted; a stored row loads in the form it was saved in.
        if (!storedRow && WiredSaveLeniency.Applies(name) && Supports(name)) {
            native = WiredSaveLeniency.Normalize(name, native);
        }

        // Room Initialized has no fields; ints and a text in a save are accepted and dropped.
        if (name == "wf_trg_room_initializes" && Supports(name)) {
            native = native with { OwnedIntParams = [], Text = "" };
        }

        // These triggers store a save in a normal form instead of refusing odd values.
        if (WiredTriggerStoreRules.Applies(name) && Supports(name)) {
            native = WiredTriggerStoreRules.Normalize(name, native, Metadata(name).OwnedDefaults);
        }

        // These selectors store a save in a normal form instead of refusing odd values.
        if (!storedRow && WiredSelectorStoreRules.Applies(name) && Supports(name)) {
            native = WiredSelectorStoreRules.Normalize(name, native, Metadata(name).OwnedDefaults);
        }

        // The board keeps its text padded and with unused slots emptied, and reads it back that way (see WiredLeaderboardConfig.Normalize).
        // The area selectors store each of x, y, width and height clamped to 0..64
        // (-5 reads back 0, 500 reads back 64) instead of refusing the save.
        if (name is "wf_slc_furni_area" or "wf_slc_users_area" && native.OwnedIntParams.Length == 4) {
            native = native with { OwnedIntParams = [.. native.OwnedIntParams.Select(value => Math.Clamp(value, 0, MaxSelectorAreaCoordinate))] };
        }

        // Give Score and Give Score To Team save a per-game limit above 10 and read it
        // back as 10 ([5, 99] and [5, 11] read back [5, 10]; [5, 99, 1] reads back [5, 10, 1]). The Give Score editor never sends more
        // than 10: its limit slider runs 1 to 11, and 11 means unlimited and is sent as 0.
        if (name is "wf_act_give_score" or "wf_act_give_score_tm" && native.OwnedIntParams.Length >= 2 && native.OwnedIntParams[1] > 10) {
            native = native with { OwnedIntParams = native.OwnedIntParams.SetItem(1, 10) };
        }

        // A variable FX box reads back its stored form, not what the editor sent (a boss bar
        // saved with colour, width and renderer -1 and a stale range target reads back 5/4/100 and its own source).
        // A save is fitted, never refused for its numbers. A stored row keeps the form it was
        // saved in, and a fresh card shows its frame unfitted until its first save.
        if (Variables.Fx.WiredVariableFxSettings.Category(name) >= 0) {
            native = storedRow
                ? native with { OwnedIntParams = Variables.Fx.WiredVariableFxSettings.Upgrade(Variables.Fx.WiredVariableFxSettings.Category(name), native.OwnedIntParams) }
                : fresh ? native
                : native with
                {
                    OwnedIntParams = Variables.Fx.WiredVariableFxSettings.Normalize(name, native.OwnedIntParams, native.VariableIds),
                    Text = Variables.Fx.WiredVariableFxSettings.FitText(name, native.Text)
                };
        }

        // Users By Name stores its names lowercased ("Robbie" reads back "robbie").
        if (name == "wf_slc_users_byname") {
            native = native with { Text = native.Text.ToLowerInvariant() };
        }

        // A Context Menu Item stores an unpicked variable slot ("n") as "0".
        if (name == Modern.Addons.WiredContextMenuRule.Addon && !native.VariableIds.IsDefault) {
            native = native with
            {
                VariableIds = [.. native.VariableIds.Select(id => Variables.WiredVariableAbsent.Is(id) ? Variables.WiredVariableAbsent.WireId : id)]
            };
        }

        if (name == "wf_xtra_var_leaderboard") {
            // A save without text is refused; only a fresh card holds no text.
            if (!storedRow && !fresh && native.Text.Length == 0) {
                return null;
            }

            var fitted = Leaderboard.WiredLeaderboardConfig.Fit(native.OwnedIntParams);
            native = native with { OwnedIntParams = fitted, Text = Leaderboard.WiredLeaderboardConfig.Normalize(native.Text, fitted) };
        }

        // The snapshot boxes' text is the hotel's listing of the saved snapshot (see HotelFrame); an editor saves it back unchanged and the
        // snapshot is captured again from the room, so re-saving an opened Match Snapshot succeeds.
        if (name is "wf_act_match_to_sshot" or "wf_cnd_match_snapshot" or "wf_cnd_not_match_snap") {
            native = native with { Text = "" };
        }

        // "bot TAB message" is split the hotel's way: a lone field is the message (see WiredBotActions.TalkText).
        if (name is "wf_act_bot_talk" or "wf_act_bot_talk_to_avatar") {
            native = native with { Text = WiredBotActions.TalkText(native.Text) };
        }

        // The connector is stored as its valid "number=text" lines only, one per
        // number with its last text, in ascending number order ("9=a 3=b -2=neg 20=c" reads back "-2=neg 3=b 9=a 20=c").
        if (name == "wf_xtra_var_text_connector") {
            native = native with { Text = Variables.WiredVariableMetadataBox.NormalizeConnector(native.Text) };
        }

        // The capturer stores a save in a normal form. A stored row keeps the form it was
        // saved in.
        if (storedRow) {
            native = WiredTextAddonRules.StoredRow(name, native);
        }
        else if (WiredTextAddonRules.Applies(name) && Supports(name)) {
            native = WiredTextAddonRules.StoredForm(name, native, Metadata(name).OwnedDefaults);
        }

        // A variable name is stored cleaned (see WiredVariableDefinitions.CleanName). A stored
        // row keeps the name it was saved with.
        if (!storedRow && Variables.WiredVariableDefinitions.IsNamed(name)) {
            native = native with { Text = Variables.WiredVariableDefinitions.CleanName(native.Text) };
        }

        return WiredNativeAuxiliaryEditor.StoredForm(name, native);
    }

    private static WiredConfiguration? CompileBuiltIn(uint itemId, string name, WiredNativeEditorConfiguration native, bool storedRow)
    {
        var p = native.OwnedIntParams;
        var furni = ImmutableDictionary.CreateBuilder<string, int>();
        var users = ImmutableDictionary.CreateBuilder<string, int>();
        ImmutableArray<int> parameters;
        var text = native.Text;
        int? quota = null;

        switch (name) {
            case "wf_trg_says_something":
                if (p.Length != 3 || p[0] is < 0 or > 1 || p[1] is < 0 or > 2 || p[2] is < 0 or > 1
                    || native.Text.Length > 1000) {
                    return null;
                }

                // A longer keyword saves, but only its first 200 characters are kept.
                if (text.Length > SaysKeywordLength) {
                    text = text[..SaysKeywordLength];
                    native = native with { Text = text };
                }

                parameters = [p[1], p[2], p[0]];
                break;
            case "wf_trg_periodically":
                if (p.Length != 1 || p[0] is < 1 or > 120 || native.Text != "") {
                    return null;
                }

                parameters = [p[0]];
                break;
            case "wf_cnd_user_count_in":
                if (p.Length != 2 || p.Any(value => value is < 0 or > 125) || p[0] > p[1]
                    || native.Text != "" || native.Quantifier is not (0 or 1 or 2)) {
                    return null;
                }

                parameters = [p[0], p[1], 0];
                users["users"] = 0;
                break;
            case "wf_act_teleport_to":
                if (p.Length != 1 || p[0] is < 0 or > 1 || native.Text != "") {
                    return null;
                }

                parameters = [p[0], native.FurniSourceTypes[0], native.UserSourceTypes[0]];
                furni["targets"] = native.FurniSourceTypes[0];
                users["users"] = native.UserSourceTypes[0];
                break;
            case "wf_trg_walks_on_furni":
                if (p.Length != 0 || native.Text != "") {
                    return null;
                }

                parameters = [native.FurniSourceTypes[0]];
                furni["items"] = native.FurniSourceTypes[0];
                break;
            case "wf_act_show_message":
                if (p.Length != 3 || p[0] is < 0 or > 1 || !ShowStyles.Contains(p[1]) || p[2] is < -1 or > 2
                    || native.Text.Length > ShowMessageMaxCharacters || native.Text.Replace("\r\n", "\n").Replace('\r', '\n').Count(c => c == '\n') >= 8) {
                    return null;
                }

                parameters = [native.UserSourceTypes[0], p[0], p[1], p[2]];
                users["users"] = native.UserSourceTypes[0];
                break;
            case "wf_cnd_furnis_hv_avtrs":
                if (p.Length != 1 || p[0] is < 0 or > 1 || native.Quantifier is not (0 or 1 or 2) || native.Text != "") {
                    return null;
                }

                parameters = [p[0], native.FurniSourceTypes[0]];
                furni["items"] = native.FurniSourceTypes[0];
                break;
            case "wf_act_move_rotate":
                if (p.Length != 2 || p[0] is < 0 or > 11 || p[1] is < 0 or > 3) {
                    return null;
                }

                if (!WiredMovementConfiguration.TryValidate(name,
                    new() { IntParams = [p[0], p[1], native.FurniSourceTypes[0]] }, out var movement, out _)) {
                    return null;
                }

                parameters = movement.IntParams;
                furni["movers"] = native.FurniSourceTypes[0];
                break;
            case "wf_act_move_to_dir":
                if (p.Length != 3 || p[0] is < 0 or > 7 || p[1] is < 0 or > 6 || p[2] is < 0 or > 1) {
                    return null;
                }

                parameters = [p[0], p[1], native.FurniSourceTypes[0], p[2]];
                furni["items"] = native.FurniSourceTypes[0];
                break;
            case "wf_act_control_clock":
                // Any operation saves and is stored clamped to 0..4 (5, 100 and int max
                // reopen as 4, -1 as 0). Older rows saved with 5 did nothing at run time; clamping them on load would change existing rooms.
                if (p.Length != 1) {
                    return null;
                }

                if (!storedRow) {
                    native = native with { OwnedIntParams = [Math.Clamp(p[0], 0, 4)] };
                }

                parameters = [native.OwnedIntParams[0], native.FurniSourceTypes[0]];
                furni["items"] = native.FurniSourceTypes[0];
                break;
            case "wf_act_join_team":
                if (p.Length != 2 || p[0] is < 1 or > 4 || p[1] is < 0 or > 2) {
                    return null;
                }

                parameters = [p[1], p[0], native.UserSourceTypes[0], 0];
                users["users"] = native.UserSourceTypes[0];
                break;
            case "wf_act_give_score":
                // The points slider runs 1 to 1000 and the radio flips the sign, so zero points cannot come from the editor.
                if (p.Length != 2 || p[0] is < -1000 or > 1000 or 0 || p[1] is < 0 or > 10) {
                    return null;
                }

                parameters = [Math.Abs(p[0]), p[0] < 0 ? 1 : 0, native.UserSourceTypes[0], p[1]];
                users["users"] = native.UserSourceTypes[0];
                quota = p[1] == 0 ? null : p[1];
                break;
            case "wf_act_set_altitude":
                if (p.Length != 2 || p[0] is < 0 or > 8000 || p[1] is < 0 or > 2) {
                    return null;
                }

                parameters = [p[1], native.FurniSourceTypes[0]];
                text = (p[0] / 100m).ToString(CultureInfo.InvariantCulture);
                furni["movers"] = native.FurniSourceTypes[0];
                break;
            case "wf_act_send_signal":
                if (p.Length != 2 || p[0] is < 0 or > 1 || p[1] is < 0 or > 1) {
                    return null;
                }

                parameters = [0, native.FurniSourceTypes[1], native.UserSourceTypes[0], p[0], p[1], 0];
                furni["items"] = native.FurniSourceTypes[0];
                furni["forwarded"] = native.FurniSourceTypes[1];
                users["users"] = native.UserSourceTypes[0];
                text = string.Join(';', native.SecondaryItems.Select(item => item.ItemId));
                break;
            case "wf_act_move_furni_as_group":
                if (p.Length != 3 || p[0] is < 0 or > 1 || p[1] is < -64 or > 64 || p[2] is < -64 or > 64) {
                    return null;
                }

                parameters = [p[0], p[1], p[2], native.FurniSourceTypes[0], native.FurniSourceTypes[1], native.UserSourceTypes[0]];
                furni["movers"] = native.FurniSourceTypes[0];
                furni["targets"] = native.FurniSourceTypes[1];
                users["users"] = native.UserSourceTypes[0];
                text = string.Join(';', native.SecondaryItems.Select(item => item.ItemId));
                break;
            default:
                return null;
        }

        var derived = new WiredConfiguration
        {
            IntParams = parameters,
            Text = text,
            SelectedItems = native.PrimaryItems.Select(item => item.ItemId).ToImmutableArray(),
            SecondarySelectedItems = native.SecondaryItems.Select(item => item.ItemId).ToImmutableArray(),
            VariableIds = native.VariableIds,
            FurniSources = furni.ToImmutable(),
            UserSources = users.ToImmutable(),
            Delay = native.Delay ?? 0,
            ScoreQuotaPerGame = quota,
            Snapshots = native.SavedState.Snapshots
        };

        if (!WiredLegacyProtocol.IsWithinLimits(derived)) {
            return null;
        }

        return derived.Bind(new(itemId, name, derived, native));
    }
}
