using System.Collections.Immutable;
using Plus.HabboHotel.Items.Wired.Modern.Actions;

namespace Plus.HabboHotel.Items.Wired.Configuration;

public static partial class WiredNativeEditorProjection
{
    /// <summary>
    /// A save with more than 20 ids in a pick list gets no answer and the box keeps its old picks. On Toggle State repeats count:
    /// 21 ids of 20 different ones are dropped and 20 ids of 10 different ones are saved. An id sent twice in a list saves once.
    /// The limit comes before the refusals of the box itself (a missing name, a pick of a wrong kind, a temporary copy), except the two source count refusals.
    /// A box saved earlier with more than 20 picks keeps them, but every editor save of it is dropped until picks are removed, as Habbo never holds more than 20.
    /// </summary>
    public static bool TryLimitPicks(WiredNativeEditorConfiguration native, out WiredNativeEditorConfiguration limited)
    {
        limited = native;

        if (native.PrimaryItems.IsDefault || native.SecondaryItems.IsDefault) {
            return true;
        }

        if (!WithinPickLimit(native)) {
            return false;
        }

        // The counts of the ids sent are kept when a list repeats an id: they size the first set of the pick order (see JavaHashSetOrder). An id
        // that names no furni is dropped later and still counts (see TryKeepLivePicks).
        ImmutableArray<WiredNativeItemReference> primary = [.. native.PrimaryItems.Distinct()], secondary = [.. native.SecondaryItems.Distinct()];
        limited = native with
        {
            PrimaryItems = primary,
            SecondaryItems = secondary,
            PrimarySent = native.PrimaryItems.Length > primary.Length ? native.PrimaryItems.Length : 0,
            SecondarySent = native.SecondaryItems.Length > secondary.Length ? native.SecondaryItems.Length : 0
        };

        return true;
    }

    /// <summary>
    /// Whether each pick list holds at most 20 ids, repeats counted. 20 ids save and 21 get no answer, with the box keeping its picks.
    /// </summary>
    public static bool WithinPickLimit(WiredNativeEditorConfiguration native) => native.PrimaryItems.IsDefault || native.SecondaryItems.IsDefault
        || native.PrimaryItems.Length <= WiredConfigurationLimits.EditorFurniLimit && native.SecondaryItems.Length <= WiredConfigurationLimits.EditorFurniLimit;

    // A sent count is 0 (no repeat) or more than the picks that were kept and at most the limit of a save.
    private static bool SentCountFits(int sent, int picks) => sent == 0 || sent > picks && sent <= WiredConfigurationLimits.EditorFurniLimit;

    public static bool WithinBounds(WiredNativeEditorConfiguration native) => native.Version == 2
        && !native.OwnedIntParams.IsDefault && native.OwnedIntParams.Length <= WiredConfigurationLimits.IntParams
        && native.Text != null && native.Text.Length <= WiredConfigurationLimits.TextCharacters
        && System.Text.Encoding.UTF8.GetByteCount(native.Text) <= ushort.MaxValue
        && !native.PrimaryItems.IsDefault && !native.SecondaryItems.IsDefault
        && native.PrimaryItems.Length <= WiredConfigurationLimits.SelectedItems && native.SecondaryItems.Length <= WiredConfigurationLimits.SelectedItems
        && native.PrimaryItems.Concat(native.SecondaryItems).All(item => item != null && (item.ItemId is > 0 and <= int.MaxValue
            || item.Wall && TemporaryItemIds.IsWallIdentity(item.ItemId)))
        && SentCountFits(native.PrimarySent, native.PrimaryItems.Length) && SentCountFits(native.SecondarySent, native.SecondaryItems.Length)
        && native.PrimaryItems.Distinct().Count() == native.PrimaryItems.Length
        && native.SecondaryItems.Distinct().Count() == native.SecondaryItems.Length
        && !native.FurniSourceTypes.IsDefault && native.FurniSourceTypes.Length <= WiredConfigurationLimits.IntParams
        && !native.UserSourceTypes.IsDefault && native.UserSourceTypes.Length <= WiredConfigurationLimits.IntParams
        && !native.VariableIds.IsDefault && native.VariableIds.Length <= WiredConfigurationLimits.IntParams
        && native.VariableIds.All(token => token != null && token.Length <= 1024)
        && native.SavedState != null && !native.SavedState.Snapshots.IsDefault
        && (native.Category == WiredBoxCategory.Action ? native.Delay is int delay && WiredConfigurationLimits.IsDelay(delay) : native.Delay == null)
        && (native.Category == WiredBoxCategory.Condition ? native.Quantifier is 0 or 1 or 2 : native.Quantifier == null)
        && (native.Category == WiredBoxCategory.Selector ? native.Filter != null && native.Inverse != null : native.Filter == null && native.Inverse == null);

    internal static bool Matches(WiredConfiguration actual, WiredConfiguration expected) => actual.Version == expected.Version
        && actual.IntParams.SequenceEqual(expected.IntParams) && actual.Text == expected.Text
        && actual.SelectedItems.SequenceEqual(expected.SelectedItems) && actual.SecondarySelectedItems.SequenceEqual(expected.SecondarySelectedItems)
        && actual.VariableIds.SequenceEqual(expected.VariableIds) && actual.Snapshots.SequenceEqual(expected.Snapshots)
        && actual.Delay == expected.Delay && actual.SelectionCode == expected.SelectionCode
        && actual.ScoreQuotaPerGame == expected.ScoreQuotaPerGame && actual.TemporaryPlacement == expected.TemporaryPlacement
        && actual.FurniSources.Count == expected.FurniSources.Count && actual.FurniSources.All(pair => expected.FurniSources.TryGetValue(pair.Key, out var value) && value == pair.Value)
        && actual.UserSources.Count == expected.UserSources.Count && actual.UserSources.All(pair => expected.UserSources.TryGetValue(pair.Key, out var value) && value == pair.Value);

    public static bool IsBound(uint itemId, WiredBoxDescriptor descriptor, WiredConfiguration runtime) =>
        runtime.Origin is { Native: not null } origin && origin.ItemId == itemId && origin.Name == descriptor.CanonicalName
        && Matches(runtime, origin.Derived)
        && TryCompile(itemId, descriptor, origin.Native, out var derived, storedRow: true) && Matches(runtime, derived);

    public static bool TryValidateRuntime(Item item, WiredBoxDescriptor descriptor, WiredConfiguration proposed,
        out WiredConfiguration validated, out string error)
    {
        validated = proposed;
        error = "Invalid native editor authority.";

        if (!IsBound(item.Id, descriptor, proposed)) {
            return false;
        }

        error = "";

        return true;
    }

    private static bool IsLive(Rooms.Room room, WiredNativeItemReference reference) =>
        room.GetRoomItemHandler().GetItem(reference.ItemId) is { IsTemporary: false } picked && picked.IsWallItem == reference.Wall;

    // Toggle State, Move/Rotate and Match to Snapshot save with an id of no furni or a wall
    // item sent with a positive id, and reopen with only their other picks; so does a second list on every card. A box that only takes certain furni refuses such a pick, so this runs after every pick rule.
    internal static bool TryKeepLivePicks(Item item, WiredBoxDescriptor descriptor, WiredConfiguration proposed, out WiredConfiguration kept)
    {
        kept = proposed;
        var native = proposed.Origin!.Native;

        if (item.GetRoom() is not { } room || native.PrimaryItems.Concat(native.SecondaryItems).All(reference => IsLive(room, reference))) {
            return true;
        }

        // An id that names no furni still counts in the number of ids sent, which sizes the first
        // set of the pick order, with or without a repeat in the list. A wall item sent with a positive id is dropped the same way and counted
        // the same way.
        var primary = native.PrimaryItems.Where(reference => IsLive(room, reference)).ToImmutableArray();
        var secondary = native.SecondaryItems.Where(reference => IsLive(room, reference)).ToImmutableArray();

        return TryCompile(item.Id, descriptor, native with
        {
            PrimaryItems = primary,
            SecondaryItems = secondary,
            PrimarySent = primary.Length < native.PrimaryItems.Length ? Math.Max(native.PrimarySent, native.PrimaryItems.Length) : native.PrimarySent,
            SecondarySent = secondary.Length < native.SecondaryItems.Length ? Math.Max(native.SecondarySent, native.SecondaryItems.Length) : native.SecondarySent
        }, out kept, AnyTriggerContext);
    }

    private const string ClickTileInteraction = "room_invisible_click_tile";

    internal static bool TryValidatePicks(Item item, WiredBoxDescriptor descriptor, WiredConfiguration proposed, out string error)
    {
        error = "Invalid native editor picks.";
        var native = proposed.Origin!.Native;
        var room = item.GetRoom();
        // Picks that name no furni, in either list, are dropped after the pick rules; loading and execution resolve the remaining eligible items
        // instead. A second-list pick that names no furni is no pick of the wrong kind, so it takes no part in the kind rules below.
        var live = native.SecondaryItems.Where(reference => room?.GetRoomItemHandler().GetItem(reference.ItemId) != null);
        var references = native.PrimaryItems.Concat(live).ToArray();

        // Picks are only meaningful in the live room that holds them; a pickless box has nothing to check there.
        if (references.Length == 0) {
            error = "";

            return true;
        }

        if (room == null) {
            return false;
        }

        // Saving a click-tile trigger that picks a furni which is not an invisible click tile
        // is refused with wiredfurni.error.require_click_tiles and no parameters.
        // The picks are only checked when they are the source; with the selector as source
        // a plain furni pick saves.
        if (descriptor.CanonicalName == "wf_trg_click_tile" && (native.FurniSourceTypes.IsDefaultOrEmpty || native.FurniSourceTypes[0] == 100)
            && references.Any(reference =>
            room.GetRoomItemHandler().GetItem(reference.ItemId)?.Definition.InteractionName != ClickTileInteraction)) {
            error = "wiredfurni.error.require_click_tiles";

            return false;
        }

        // Teleport to Room only forwards through WIRED Room Linkers; the client text for this key is
        // "Can only select wired room linkers!". The picks are only checked when the picked
        // furni are the source; a plain furni picked with the triggering furni as source saves.
        if (descriptor.CanonicalName == "wf_act_teleport_to_room" && (native.FurniSourceTypes.IsDefaultOrEmpty || native.FurniSourceTypes[0] == 100)
            && native.PrimaryItems.Any(reference =>
            room.GetRoomItemHandler().GetItem(reference.ItemId)?.Definition.InteractionType != InteractionType.WiredRoomLinker)) {
            error = "wiredfurni.error.require_room_linker";

            return false;
        }

        // The client never filters furni picks itself (it only checks the wall flag and the furni limit); these keys exist only as server refusals shown on save.
        var picksSelected = native.FurniSourceTypes.IsDefaultOrEmpty || native.FurniSourceTypes[0] == 100;

        // Counter boxes drive Wired counters and game timers; client text: "Can only select counter furni."
        if (descriptor.CanonicalName is "wf_act_control_clock" or "wf_act_adjust_clock" or "wf_trg_clock_counter" or "wf_cnd_counter_time_matches"
            && picksSelected && native.PrimaryItems.Any(reference =>
                room.GetRoomItemHandler().GetItem(reference.ItemId) is not { } picked || !WiredCounterController.Recognizes(picked))) {
            error = "wiredfurni.error.require_counter_furni";

            return false;
        }

        // OR evaluation scopes picked conditions and add-ons; client text: "Can only select WIRED Conditions and Add-Ons!"
        if (descriptor.CanonicalName == "wf_xtra_or_eval" && picksSelected && native.PrimaryItems.Any(reference =>
            room.GetRoomItemHandler().GetItem(reference.ItemId)?.Definition.WiredDescriptor is not { Category: WiredBoxCategory.Condition or WiredBoxCategory.Addon })) {
            error = "wiredfurni.error.condition_evaluation_furni";

            return false;
        }

        bool AllAntennas(IEnumerable<WiredNativeItemReference> picks) =>
            picks.All(reference => room.GetRoomItemHandler().GetItem(reference.ItemId) is { } picked && WiredStackEngine.IsSignalAntenna(picked));

        if (descriptor.CanonicalName is "wf_act_send_signal" or "wf_act_neg_send_signal" && native.FurniSourceTypes[0] is 100 or 101
            && !AllAntennas(native.FurniSourceTypes[0] == 100 ? native.PrimaryItems : native.SecondaryItems)) {
            error = "wiredfurni.error.require_antenna_furni";

            return false;
        }

        if (descriptor.CanonicalName == "wf_trg_recv_signal" && proposed.FurniSources.GetValueOrDefault("items") == WiredSources.Selected
            && !AllAntennas(native.PrimaryItems)) {
            error = "wiredfurni.error.require_antenna_furni";

            return false;
        }

        error = "";

        return true;
    }
}
