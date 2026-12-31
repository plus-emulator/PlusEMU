using System.Collections.Concurrent;
using System.Collections.Immutable;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Items.Wired.Ui;

namespace Plus.HabboHotel.Items.Wired.Configuration;

/// <summary>Native records own editor data; runtime fields are checked immutable projections.</summary>
public static partial class WiredNativeEditorProjection
{
    private const int MaxSelectorAreaCoordinate = 64;
    // The Show Message editor takes eight lines of at most 400 characters.
    internal const int ShowMessageMaxCharacters = 400;
    private static readonly int[] ShowStyles = [34, 200, 201, 202, 210, 211, 212, 220, 221, 222, 223, 224, 225, 226, 227, 228, 229, 250, 251, 252];

    private static readonly HashSet<string> BuiltIn = ["wf_trg_says_something", "wf_trg_walks_on_furni", "wf_trg_periodically",
        "wf_cnd_user_count_in", "wf_act_teleport_to", "wf_act_show_message", "wf_cnd_furnis_hv_avtrs", "wf_act_move_rotate",
        "wf_act_move_to_dir", "wf_act_control_clock", "wf_act_join_team", "wf_act_give_score", "wf_act_set_altitude",
        "wf_act_send_signal", "wf_act_move_furni_as_group"];

    // The auxiliary editor is asked first for every category (variable/chest triggers, conditions and effects live there);
    // the ordinary per-category helpers handle the rest. A name belongs to exactly one helper.
    public static bool Supports(string name) => WiredBoxRegistry.TryGetPlugin(name, out _) || BuiltIn.Contains(name) || WiredNativeAuxiliaryEditor.Supports(name)
        || WiredBoxRegistry.TryGet(name, out var descriptor) && descriptor.Category switch
        {
            WiredBoxCategory.Trigger => WiredNativeTriggerEditor.Supports(name),
            WiredBoxCategory.Action => WiredNativeActionEditor.Supports(name),
            WiredBoxCategory.Condition => WiredNativeConditionEditor.Supports(name),
            WiredBoxCategory.Selector => WiredNativeSelectorEditor.Supports(name),
            _ => false
        };

    /// <summary>The registry editor code; code 0 is a valid dialog (says-something, toggle-state).</summary>
    public static int Code(string name) => WiredBoxRegistry.TryGetPlugin(name, out var plugin) ? plugin.EditorCode
        : WiredBoxRegistry.TryGet(name, out var descriptor) ? descriptor.EditorCode
        : throw new InvalidDataException("This native editor projection is unavailable.");

    // Cards reopen their picks, and a second pick list, in Java HashSet order (see WiredLegacyProtocol.JavaHashSetOrder).
    // The cards below keep the sent order, because Habbo's order for them is not known: chests, coin chests, a room linker, dataframes, a custom contract, Or Evaluation, the text outputs,
    // a leaderboard, a text input, cards that take only a selector as their furni source, and Link Speaker (no pick source).
    private static readonly HashSet<string> UnprovenPickCards = new(StringComparer.Ordinal)
    {
        "wf_act_move_furni_to", "wf_act_init_transaction", "wf_cnd_chest_has_items", "wf_act_give_currency", "wf_act_give_furni",
        "wf_act_teleport_to_room", "wf_act_send_dataframe", "wf_trg_receive_dataframe", "wf_act_override_height", "wf_act_progress_ach",
        "wf_act_progress_reward_track", "wf_xtra_custom_contract", "wf_xtra_or_eval", "wf_xtra_scan_chest_furni_by_type",
        "wf_xtra_link_speaker", "wf_xtra_text_output_furni_name", "wf_xtra_text_output_variable", "wf_act_give_effect",
        "wf_act_give_reward", "wf_act_reset_reward_track", "wf_act_mute_triggerer", "wf_act_remove_furni", "wf_cnd_not_wearing_b",
        "wf_cnd_not_wearing_fx", "wf_cnd_slc_quantity", "wf_cnd_user_level", "wf_cnd_wearing_badge", "wf_cnd_wearing_effect",
        "wf_trg_at_time_long", "wf_xtra_achievement_enabler", "wf_xtra_global_placeholder", "wf_xtra_text_input_variable",
        "wf_xtra_var_fx_boss", "wf_xtra_var_fx_health", "wf_xtra_var_fx_level", "wf_xtra_var_fx_number", "wf_xtra_var_fx_progress",
        "wf_xtra_var_fx_status", "wf_xtra_var_leaderboard", "wf_xtra_var_web_api", "wf_xtra_text_output_username", "wf_var_dailytask",
        "wf_var_echo", "wf_var_pointer", "wf_var_quest", "wf_var_quest_chain", "wf_var_reference",
        WiredGroupActions.Invite, WiredGroupActions.Remove, WiredGroupActions.MembershipTrigger,
        Modern.Addons.WiredContextMenuRule.Addon, Modern.Addons.WiredContextMenuRule.Trigger,
        WiredUiRules.InputTrigger, WiredUiRules.ClosedTrigger, WiredUiRules.IsOpenCondition, WiredUiRules.NotOpenCondition,
        WiredUiRules.OpenAction, WiredUiRules.CloseAction, "wf_act_pet_move"
    };

    private static readonly ConcurrentDictionary<string, WiredNativeEditorMetadata> BuiltInMetadata = new(StringComparer.Ordinal);

    public static WiredNativeEditorMetadata Metadata(string name)
    {
        if (WiredBoxRegistry.TryGetPlugin(name, out var plugin)) {
            return Plugins.WiredPluginEditor.Metadata(plugin.Plugin!);
        }

        // Plugin fields may change on reload. Only the exact names of built-in boxes have fixed editor settings.
        return WiredBoxRegistry.TryGet(name, out var descriptor) && name == descriptor.CanonicalName
            ? BuiltInMetadata.GetOrAdd(descriptor.CanonicalName, CreateMetadata)
            : CreateMetadata(name);
    }

    private static WiredNativeEditorMetadata CreateMetadata(string name)
    {
        var metadata = Define(name);

        // These four cards refuse every save with picks in the first list (chests, a room linker)
        // and keep a second list saved alone, reopening it in HashSet order.
        if (UnprovenPickCards.Contains(name) || Cinematic.WiredCinematicRules.IsBox(name)) {
            return name is "wf_act_give_currency" or "wf_act_give_furni" or "wf_act_teleport_to_room" or "wf_cnd_chest_has_items"
                ? metadata with { HashSetSecondaryPickOrder = true } : metadata;
        }

        // Every card keeps a second list and reopens it in HashSet order, with a second
        // selector or without. Chest Has Item Type keeps the sent order of its second list: a save without chests is refused, so Habbo's order is not known.
        return metadata with { HashSetPickOrder = true, HashSetSecondaryPickOrder = name != "wf_cnd_chest_has_item_type" };
    }

    private static WiredNativeEditorMetadata Define(string name) => name switch
    {
        // Says borrows the Sept9 reset defaults; remaining footer fields advertise local support.
        // No Sept16 server metadata oracle is claimed.
        "wf_trg_says_something" => new([], [], [], [], [0, 0, 1], false),
        // Walk/Show footer defaults are local support; Condition borrows Sept9, not Sept16 metadata.
        "wf_trg_walks_on_furni" => new([[100, 200]], [], [100], [], [], false),
        "wf_act_show_message" => new([], [[0, 200, 201]], [], [0], [0, 202, -1], false),
        "wf_cnd_furnis_hv_avtrs" => new([[0, 100, 200, 201]], [], [100], [], [1], false),
        // Complete Sept9 server footers are borrowed; no official Sept16/v86 metadata claim.
        "wf_trg_periodically" => new([], [], [], [], [1], false),
        "wf_cnd_user_count_in" => new([], [], [], [], [1, 50], false),
        "wf_act_teleport_to" => new([[0, 100, 200, 201]], [[0, 200, 201]], [100], [0], [0], false),
        // Rotate owns two fields; the frame adds the hotel's third (FrameDefaults, HotelFrame). Wall picks are allowed
        // and skipped by the mover, which only moves floor furni.
        "wf_act_move_rotate" => new([[0, 100, 200, 201]], [], [100], [], [0, 0], true),
        "wf_act_move_to_dir" => new([[0, 100, 200, 201]], [], [100], [], [0, 0, 1], false),
        "wf_act_control_clock" => new([[0, 100, 200, 201]], [], [100], [], [0], false),
        "wf_act_join_team" => new([], [[0, 200, 201]], [], [0], [1, 0], false),
        "wf_act_give_score" => new([], [[0, 200, 201]], [], [0], [5, 0], false),
        "wf_act_set_altitude" => new([[0, 100, 200, 201]], [], [100], [], [0, 0], true),
        "wf_act_send_signal" => new([[0, 100, 101, 200, 201], [0, 100, 101, 200, 201]], [[0, 200, 201]], [100, 200], [200], [0, 0], false),
        // This is the reviewed executable local subset, not an official Group metadata oracle.
        "wf_act_move_furni_as_group" => new([[0, 100, 101, 200, 201], [0, 100, 101, 200, 201]], [[0, 200, 201]], [100, 0], [0], [1, 0, 0], true),
        _ => CategoryMetadata(name)
    };

    /// <summary>
    /// A stack with Bot Reaches User offers source 10 and a stack with Click User offers 11,
    /// inserted after 0 in every user slot of every box in that stack. Other triggers add nothing; furni slots and defaults never change.
    /// </summary>
    public static ImmutableArray<int> TriggerContextSources(IEnumerable<string> stackBoxNames)
    {
        var names = stackBoxNames.ToHashSet(StringComparer.Ordinal);

        return [.. new[]
            {
                (Name: "wf_trg_bot_reached_avtr", Source: WiredSources.ReachedUser), (Name: "wf_trg_click_user", Source: WiredSources.ClickedUser),
                (Name: Modern.Addons.WiredContextMenuRule.Trigger, Source: WiredSources.ClickedUser)
            }.Where(entry => names.Contains(entry.Name)).Select(entry => entry.Source).Distinct()];
    }

    public static WiredNativeEditorMetadata WithTriggerContext(WiredNativeEditorMetadata metadata, ImmutableArray<int> contextSources) =>
        contextSources.IsDefaultOrEmpty ? metadata : metadata with
        {
            UsersAllowed = [.. metadata.UsersAllowed.Select(group => group.Contains(WiredSources.Trigger)
                ? group.Take(1).Concat(contextSources.Where(source => !group.Contains(source))).Concat(group.Skip(1)).ToImmutableArray() : group)]
        };

    // Both trigger-context sources, for callers that stand for a stack with either trigger.
    public static readonly ImmutableArray<int> AnyTriggerContext = [WiredSources.ReachedUser, WiredSources.ClickedUser];

    private static WiredNativeEditorMetadata CategoryMetadata(string name) => WiredNativeAuxiliaryEditor.Supports(name)
        ? WiredNativeAuxiliaryEditor.Metadata(name)
        : WiredBoxRegistry.TryGet(name, out var descriptor)
            ? descriptor.Category switch
            {
                WiredBoxCategory.Trigger => WiredNativeTriggerEditor.Metadata(name),
                WiredBoxCategory.Action => WiredNativeActionEditor.Metadata(name),
                WiredBoxCategory.Condition => WiredNativeConditionEditor.Metadata(name),
                WiredBoxCategory.Selector => WiredNativeSelectorEditor.Metadata(name),
                _ => throw new InvalidDataException("This native editor projection is unavailable.")
            }
            : throw new InvalidDataException("This native editor projection is unavailable.");

    /// <summary>
    /// The localization key the editor reports when a furni source is outside the card's allowed group.
    /// The error has no parameters. User sources keep the generic refusal.
    /// </summary>
    public static string? SourceRejectionKey(WiredBoxDescriptor descriptor, WiredNativeEditorConfiguration native)
    {
        if (!Supports(descriptor.CanonicalName)) {
            return null;
        }

        // A leaderboard whose override variables do not match its override count is refused
        // with this key.
        if (descriptor.CanonicalName == "wf_xtra_var_leaderboard") {
            return "wiredfurni.error.variable_leaderboard.invalid_configuration";
        }

        // Freeze User with effect 5 is refused with this key and no parameters.
        if (descriptor.CanonicalName == "wf_act_freeze" && native.OwnedIntParams is [< 0 or > 4, _]) {
            return "wiredfurni.error.invalid_freeze_effect";
        }

        // Set Furni Highlight and Set Furni Visibility answer each refused value with its
        // own key.
        if (WiredFurniVisualRules.Applies(descriptor.CanonicalName)
            && WiredFurniVisualRules.ValueRefusal(descriptor.CanonicalName, WiredFurniVisualRules.Normalize(descriptor.CanonicalName, native,
                Metadata(descriptor.CanonicalName).OwnedDefaults).OwnedIntParams) is { } refusal) {
            return refusal;
        }

        // A new save of any action box is held to the delay the editor offers.
        if (native.Delay is int delay && !WiredConfigurationLimits.IsEditorDelay(delay)) {
            return WiredConfigurationLimits.DelayKey;
        }

        if (WiredFurniVisualRules.Applies(descriptor.CanonicalName)) {
            if (WiredFurniVisualRules.UserSourceRefusal(native, Metadata(descriptor.CanonicalName)) is { } userSource) {
                return userSource;
            }
        }

        // With picked furni as its source (100), Control Clock refuses a wall pick (a negative
        // id) with this key, also when no furni has that id. The editor takes no wall picks, so such a save never compiles. An empty source
        // list counts as 100, like the other pick checks.
        if (descriptor.CanonicalName == "wf_act_control_clock" && (native.FurniSourceTypes.IsDefaultOrEmpty || native.FurniSourceTypes[0] == 100)
            && native.PrimaryItems.Any(reference => reference.Wall)) {
            return "wiredfurni.error.require_counter_furni";
        }

        var metadata = Metadata(descriptor.CanonicalName);

        var allowed = metadata.FurniAllowed;

        if (native.FurniSourceTypes.Length == allowed.Length
            && native.FurniSourceTypes.Where((source, index) => !allowed[index].Contains(source)).Any()) {
            return "wiredfurni.error.invalid_furni_source";
        }

        return WiredEditorStoreRules.SourceRefusal(descriptor.CanonicalName, native, metadata);
    }

    /// <summary>
    /// The key a client save is refused with before it is compiled, or null. The capturer
    /// refuses an odd name or a second variable with its own key, and a Says text may not capture one name twice. A fresh capturer opens
    /// with an empty name, which only a save is refused for.
    /// </summary>
    public static string? SaveRefusal(WiredBoxDescriptor descriptor, WiredNativeEditorConfiguration native) =>
        Supports(descriptor.CanonicalName)
            ? WiredTextAddonRules.Refusal(descriptor.CanonicalName, native) ?? Cinematic.WiredCinematicRules.SaveRefusal(descriptor.CanonicalName, native)
                ?? Speech.WiredSpeechVisibilityRules.SaveRefusal(descriptor.CanonicalName, native)
            : null;

    /// <summary>
    /// A save the hotel drops without any reply: no error and no save success.
    /// Examples: Join Team with team 9, and Give Score To Team with team 9.
    /// </summary>
    public static bool DroppedWithoutReply(WiredBoxDescriptor descriptor, WiredNativeEditorConfiguration native) =>
        descriptor.CanonicalName switch
        {
            "wf_act_join_team" => native.OwnedIntParams is [< 1 or > 4, _],
            "wf_act_give_score_tm" => native.OwnedIntParams is [_, _, < 1 or > 4],
            // Highlight and Visibility drop a save with an unknown user source.
            WiredFurniVisualRules.Highlight or WiredFurniVisualRules.Visibility => WiredFurniVisualRules.DroppedWithoutReply(native),
            _ => WiredEditorStoreRules.DroppedWithoutReply(descriptor.CanonicalName, native)
        };

    /// <summary>
    /// The frame as the hotel sends it. move_rotate and match_to_sshot end with a hotel-owned int that is 1 until the first save and 0
    /// after it, whatever was saved: match_to_sshot saved with [1,0,0,0] reopens with [1,0,0,0,0], and
    /// move_rotate saved with its defaults [0,0] and no picks reopens with [0,0,0].
    /// A saved match_to_sshot frame carries its snapshot as text, one "id,state,rotation,x,y,altitude" entry per
    /// furni with N for each part the saved options do not restore ([0,0,0,0] gives "id,N,N,N,N,N").
    /// </summary>
    /// <summary>
    /// A save may echo the frame's trailing hotel-owned int (see <see cref="HotelFrame"/>); the hotel accepts it and keeps only the box's
    /// own fields. Examples: move_rotate saved with [0,0,1] and match_to_sshot with [0,0,0,0,1] are accepted.
    /// </summary>
    public static WiredNativeEditorConfiguration WithoutHotelInt(string name, WiredNativeEditorConfiguration native)
    {
        if (name is not ("wf_act_move_rotate" or "wf_act_match_to_sshot") || !Supports(name)) {
            return native;
        }

        var owned = Metadata(name).OwnedDefaults.Length;
        var p = native.OwnedIntParams;

        return p.Length == owned + 1 && p[^1] is 0 or 1 ? native with { OwnedIntParams = p[..owned] } : native;
    }

    public static WiredNativeEditorConfiguration HotelFrame(WiredBoxDescriptor descriptor, WiredNativeEditorConfiguration native)
    {
        var name = descriptor.CanonicalName;

        if (name is "wf_cnd_match_snapshot" or "wf_cnd_not_match_snap" or "wf_trg_stuff_state" && Supports(name)) {
            var p = native.OwnedIntParams;
            bool Ticked(int index) => index < p.Length && p[index] == 1;

            // Stuff State lists the state when its one option is 1 and nothing else. A save
            // without ints stores the option as 1 and still lists no state.
            return native.SavedState.Snapshots.IsDefaultOrEmpty ? native : native with
            {
                Text = SnapshotText(native.SavedState.Snapshots, name == "wf_trg_stuff_state"
                    ? new(Ticked(0) && !native.SavedState.StateDropped, false, false, false) : new(Ticked(0), Ticked(1), Ticked(2), Ticked(3)))
            };
        }

        if (name is not ("wf_act_move_rotate" or "wf_act_match_to_sshot") || !Supports(name)) {
            return native;
        }

        var frame = native with { OwnedIntParams = [.. native.OwnedIntParams, native.NeverSaved ? 1 : 0] };

        if (name == "wf_act_match_to_sshot" && !native.NeverSaved && native.OwnedIntParams.Length == 4) {
            var p = native.OwnedIntParams;
            string Part(bool kept, string value) => kept ? value : "N";
            frame = frame with
            {
                Text = string.Join(';', native.SavedState.Snapshots.Where(entry => entry.Wall == null).OrderByDescending(entry => entry.ItemId)
                    .Select(entry => string.Join(',', entry.ItemId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        Part(p[0] == 1, entry.State.Length == 0 ? "0" : entry.State),
                        Part(p[1] == 1, entry.Rotation.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                        Part(p[2] == 1, entry.X.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                        Part(p[2] == 1, entry.Y.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                        Part(p[3] == 1, entry.Z.ToString(System.Globalization.CultureInfo.InvariantCulture)))))
            };
        }

        return frame;
    }

    /// <summary>
    /// The snapshot conditions' saved text. A wall entry is the negated wall id, the state, the wall tile, the offset along the wall,
    /// the altitude in hundredths and the side. A floor entry is id,state,rotation,x,y,altitude in hundredths. Entries go highest id first,
    /// and a part the unticked options do not restore is not masked in wall entries. The editor never reads the text, only the four option ints.
    /// </summary>
    internal static string SnapshotText(IEnumerable<WiredFurniSnapshot> snapshots) => SnapshotText(snapshots, new(true, true, true, true));

    /// <summary>The fields of a snapshot entry an option keeps. A floor entry writes N for each field its option leaves unticked.</summary>
    internal readonly record struct SnapshotFields(bool State, bool Rotation, bool Position, bool Altitude);

    internal static string SnapshotText(IEnumerable<WiredFurniSnapshot> snapshots, SnapshotFields kept)
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        string Part(bool keep, string value) => keep ? value : "N";

        return string.Join(';', snapshots.Where(entry => entry.Wall == null).OrderByDescending(entry => entry.ItemId)
            .Select(entry => string.Join(',', entry.ItemId.ToString(invariant), Part(kept.State, entry.State.Length == 0 ? "0" : entry.State),
                Part(kept.Rotation, entry.Rotation.ToString(invariant)), Part(kept.Position, entry.X.ToString(invariant)),
                Part(kept.Position, entry.Y.ToString(invariant)),
                Part(kept.Altitude, ((long)Math.Round(entry.Z * 100, MidpointRounding.AwayFromZero)).ToString(invariant))))
            .Concat(snapshots.Where(entry => entry.Wall != null).OrderBy(entry => entry.ItemId).Select(entry =>
            {
                var wall = entry.Wall!;
                var altitude = wall.NativeAltitude ?? wall.CapturedAltitudeHundredths;

                return string.Join(',', (-(long)entry.ItemId).ToString(invariant), entry.State.Length == 0 ? "0" : entry.State,
                    wall.TileX.ToString(invariant), wall.TileY.ToString(invariant), wall.LocalX.ToString(invariant),
                    altitude?.ToString(invariant) ?? wall.PixelY.ToString(invariant), wall.Left ? "l" : "r");
            })));
    }

    /// <summary>
    /// The default int list the frame advertises. move_rotate and match_to_sshot end it with the hotel-owned int at its unsaved value 1:
    /// [0,0,1] and [0,0,0,0,1]. The editors never read it, so resetting to these defaults saves the same fields as before.
    /// </summary>
    public static ImmutableArray<int> FrameDefaults(string name, WiredNativeEditorMetadata metadata) =>
        name is "wf_act_move_rotate" or "wf_act_match_to_sshot" ? [.. metadata.OwnedDefaults, 1] : metadata.OwnedDefaults;

    public const string SourceCountKey = "wiredfurni.error.invalid_furni_source_count";
    public const string UserSourceCountKey = "wiredfurni.error.invalid_user_source_count";

    /// <summary>
    /// Furni source slots as the hotel stores them. A save of send_signal with one furni source [100] is stored as [100, 200],
    /// the second slot keeping its default. A furni source on a box without furni slots gets this count key.
    /// </summary>
    public static bool TryFillSourceSlots(WiredBoxDescriptor descriptor, WiredNativeEditorConfiguration native,
        out WiredNativeEditorConfiguration filled, out string? error)
    {
        filled = native;
        error = null;

        if (!Supports(descriptor.CanonicalName) || native.FurniSourceTypes.IsDefault) {
            return true;
        }

        var metadata = Metadata(descriptor.CanonicalName);

        // Set Furni Highlight, Set Furni Visibility and Bot Reaches Furni keep the default
        // for a user source slot that is left out, and refuse an extra slot with its own key.
        if ((WiredFurniVisualRules.Applies(descriptor.CanonicalName) || descriptor.CanonicalName == "wf_trg_bot_reached_stf"
                || WiredSaveLeniency.PadsUserSources(descriptor.CanonicalName))
            && native.UserSourceTypes.Length != metadata.UsersAllowed.Length) {
            if (native.UserSourceTypes.Length > metadata.UsersAllowed.Length) {
                error = WiredFurniVisualRules.UserSourceCountKey;

                return false;
            }

            filled = native with { UserSourceTypes = [.. native.UserSourceTypes, .. metadata.UserDefaults.Skip(native.UserSourceTypes.Length)] };
            native = filled;
        }

        // These boxes read an empty user source list as the frame default.
        if (WiredSaveLeniency.FillsEmptyUserSources(descriptor.CanonicalName) && native.UserSourceTypes.IsEmpty && metadata.UsersAllowed.Length > 0) {
            filled = native with { UserSourceTypes = metadata.UserDefaults };
            native = filled;
        }

        // The projectile keeps the frame default for a user source slot that is left out.
        if (descriptor.CanonicalName == "wf_xtra_rotate_to_dir" && !native.UserSourceTypes.IsDefault
            && native.UserSourceTypes.Length < metadata.UsersAllowed.Length) {
            filled = native with { UserSourceTypes = [.. native.UserSourceTypes, .. metadata.UserDefaults.Skip(native.UserSourceTypes.Length)] };
            native = filled;
        }

        var slots = metadata.FurniAllowed.Length;
        var given = native.FurniSourceTypes.Length;

        // A user source on a box without a user selector is refused with this key.
        if (metadata.UsersAllowed.Length == 0 && !native.UserSourceTypes.IsDefaultOrEmpty) {
            error = UserSourceCountKey;

            return false;
        }

        if (metadata.LegacySlots > 0 && given == metadata.LegacySlots || given == slots) {
            return true;
        }

        if (given > slots) {
            error = SourceCountKey;

            return false;
        }

        filled = native with { FurniSourceTypes = [.. native.FurniSourceTypes, .. metadata.FurniDefaults.Skip(given).Take(slots - given)] };

        return filled.FurniSourceTypes.Length == slots;
    }

    /// <summary>Characters of a Says Something keyword the hotel keeps.</summary>
    public const int SaysKeywordLength = 200;

    public static bool TryCompile(uint itemId, WiredBoxDescriptor descriptor, WiredNativeEditorConfiguration native,
        out WiredConfiguration runtime, ImmutableArray<int> triggerContext = default, bool storedRow = false, bool fresh = false)
    {
        if (descriptor.Plugin != null) {
            return Plugins.WiredPluginEditor.TryCompile(itemId, descriptor, native, storedRow, out runtime);
        }

        runtime = new();
        var name = descriptor.CanonicalName;

        if (NormalizeEditorSave(descriptor, native, storedRow, fresh) is not { } normalized) {
            return false;
        }

        native = normalized;

        if (itemId == 0 || !Supports(name) || native.Version != 2 || native.Category != descriptor.Category
            || native.NativeCode != Code(name) || !WithinBounds(native)) {
            return false;
        }

        var metadata = WithTriggerContext(Metadata(name), triggerContext);

        var legacy = metadata.LegacySlots > 0 && native.FurniSourceTypes.Length == metadata.LegacySlots
            && native.UserSourceTypes.Length == metadata.LegacySlots;

        if (!legacy && (native.FurniSourceTypes.Length != metadata.FurniAllowed.Length
            || native.UserSourceTypes.Length != metadata.UsersAllowed.Length)
            // A stored row passed the source lists that applied when it was saved; the lists follow the official editors and may narrow later.
            || !storedRow && native.FurniSourceTypes.Where((source, index) => !metadata.FurniAllowed[index].Contains(source)).Any()
            || !storedRow && native.UserSourceTypes.Where((source, index) => !metadata.UsersAllowed[index].Contains(source)).Any()
            // Likewise a stored row keeps the wall picks it was saved with when a card later stops allowing them.
            || !storedRow && !metadata.AllowWall && native.PrimaryItems.Concat(native.SecondaryItems).Any(item => item.Wall)
            || BuiltIn.Contains(name) && native.VariableIds.Length != 0) {
            return false;
        }

        if (!BuiltIn.Contains(name)) {
            if (!TryCompileCategory(descriptor, native, out var derivedCategory) || !WiredLegacyProtocol.IsWithinLimits(derivedCategory)) {
                return false;
            }

            runtime = derivedCategory.Bind(new(itemId, name, derivedCategory, native));

            return true;
        }

        if (CompileBuiltIn(itemId, name, native, storedRow) is not { } compiled) {
            return false;
        }

        runtime = compiled;

        return true;
    }

    /// <summary>The editor record every card starts from: category metadata defaults, valid by construction.</summary>
    public static WiredNativeEditorConfiguration DefaultNative(WiredBoxDescriptor descriptor)
    {
        if (descriptor.Plugin != null) {
            return Plugins.WiredPluginEditor.DefaultNative(descriptor);
        }

        var metadata = Metadata(descriptor.CanonicalName);

        return new()
        {
            Category = descriptor.Category,
            NativeCode = descriptor.EditorCode,
            OwnedIntParams = metadata.OwnedDefaults,
            FurniSourceTypes = metadata.FurniDefaults,
            UserSourceTypes = metadata.UserDefaults,
            VariableIds = metadata.VariableDefaults,
            Delay = descriptor.Category == WiredBoxCategory.Action ? 0 : null,
            Quantifier = descriptor.Category == WiredBoxCategory.Condition ? 0 : null,
            Filter = descriptor.Category == WiredBoxCategory.Selector ? false : null,
            Inverse = descriptor.Category == WiredBoxCategory.Selector ? false : null
        };
    }

    /// <summary>The compiled default runtime for a fresh card, or null when the name has no native mapping yet.</summary>
    public static WiredConfiguration? DefaultRuntime(uint itemId, WiredBoxDescriptor descriptor) =>
        Supports(descriptor.CanonicalName) && TryCompile(itemId, descriptor, DefaultNative(descriptor) with { NeverSaved = true }, out var runtime, fresh: true) ? runtime : null;

    /// <summary>The editor record behind a bound runtime; an unbound runtime has no editor representation.</summary>
    public static bool TryProject(Item item, WiredBoxDescriptor descriptor, WiredConfiguration runtime,
        out WiredNativeEditorConfiguration native)
    {
        native = new();

        if (!Supports(descriptor.CanonicalName) || !IsBound(item.Id, descriptor, runtime)) {
            return false;
        }

        native = runtime.Origin!.Native;

        return true;
    }

    public static int SourceForRole(WiredConfiguration runtime, string role) => runtime.FurniSources.GetValueOrDefault(role);

    public static bool UsesSecondary(WiredConfiguration runtime, string role, bool legacySecondary) => runtime.Origin?.Native != null
        ? SourceForRole(runtime, role) == 101 : legacySecondary;
}
