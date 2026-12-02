using System.Collections.Concurrent;
using System.Collections.Immutable;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.Plugin.Protocol;

namespace Plus.HabboHotel.Items.Wired.Plugins;

/// <summary>The editor of a plugin box: what the client may send, and how a save turns into the settings of the box.</summary>
internal static class WiredPluginEditor
{
    private static readonly ImmutableArray<int> FurniSources = [WiredSources.Trigger, WiredSources.Selected, WiredSources.Selector, WiredSources.Signal];
    private static readonly ImmutableArray<int> UserSources = [WiredSources.Trigger, WiredSources.Selector, WiredSources.Signal];

    // These editors carry state that the plugin never sees, or a second pick list that a plugin box cannot use:
    // snapshots of the room, a frame int of the hotel, antennas and group targets.
    private static readonly HashSet<string> Withheld = new(StringComparer.Ordinal)
    {
        "wf_act_match_to_sshot", "wf_cnd_match_snapshot", "wf_cnd_not_match_snap", "wf_trg_stuff_state", "wf_act_move_rotate",
        "wf_act_send_signal", "wf_act_neg_send_signal", "wf_act_move_furni_as_group", "wf_trg_recv_signal",
    };

    private static readonly ConcurrentDictionary<WiredBoxCategory, IReadOnlyList<string>> BorrowableByCategory = new();

    /// <summary>
    /// The built-in boxes whose editor a plugin box of the same category can use: boxes with an editor of their own, no variables,
    /// no hidden state, and a default that saves as it is.
    /// </summary>
    public static IReadOnlyList<string> Borrowable(WiredBoxCategory category) => BorrowableByCategory.GetOrAdd(category, kind =>
        kind is WiredBoxCategory.Trigger or WiredBoxCategory.Action or WiredBoxCategory.Condition
            ? WiredBoxRegistry.All
                .Where(descriptor => descriptor.Category == kind && !Withheld.Contains(descriptor.CanonicalName) && descriptor.ConfigurationReference != "WiredTrading"
                    && WiredNativeEditorProjection.Supports(descriptor.CanonicalName)
                    && WiredNativeEditorProjection.Metadata(descriptor.CanonicalName).VariableDefaults.IsDefaultOrEmpty
                    && WiredNativeEditorProjection.TryCompile(1, descriptor, WiredNativeEditorProjection.DefaultNative(descriptor), out _))
                .Select(descriptor => descriptor.CanonicalName)
                .Order(StringComparer.Ordinal)
                .ToArray()
            : []);

    public static bool CanBorrow(WiredBoxCategory category, string builtInBox) => Borrowable(category).Contains(builtInBox, StringComparer.Ordinal);

    public static WiredNativeEditorMetadata Metadata(WiredPluginDefinition box)
    {
        if (box.Way == WiredEditorWay.Existing) {
            return WiredNativeEditorProjection.Metadata(box.Editor);
        }

        var furni = box.Field(WiredFieldKind.FurniSource) != null;
        var users = box.Field(WiredFieldKind.AvatarSource) != null;

        return new(furni ? [FurniSources] : [], users ? [UserSources] : [], furni ? [WiredSources.Selected] : [], users ? [WiredSources.Trigger] : [],
            [.. Enumerable.Range(0, box.Slots).Select(slot => SlotField(box, slot)?.Default ?? 0)], false);
    }

    /// <summary>What a save may hold. The avatar of a click trigger or a bot trigger of the stack is a source too, as for the boxes of the hotel.</summary>
    private static WiredNativeEditorMetadata SaveMetadata(WiredPluginDefinition box) =>
        WiredNativeEditorProjection.WithTriggerContext(Metadata(box), WiredNativeEditorProjection.AnyTriggerContext);

    public static WiredNativeEditorConfiguration DefaultNative(WiredBoxDescriptor descriptor)
    {
        var box = descriptor.Plugin!;

        if (box.Way == WiredEditorWay.Existing && WiredBoxRegistry.TryGet(box.Editor, out var borrowed)) {
            return WiredNativeEditorProjection.DefaultNative(borrowed) with { Category = descriptor.Category, NativeCode = descriptor.EditorCode };
        }

        var metadata = Metadata(box);

        return new()
        {
            Category = descriptor.Category,
            NativeCode = descriptor.EditorCode,
            OwnedIntParams = metadata.OwnedDefaults,
            FurniSourceTypes = metadata.FurniDefaults,
            UserSourceTypes = metadata.UserDefaults,
            Delay = descriptor.Category == WiredBoxCategory.Action ? 0 : null,
            Quantifier = descriptor.Category == WiredBoxCategory.Condition ? 0 : null,
        };
    }

    /// <summary>
    /// Checks a save against the fields of the box. A stored row is matched by name, not by code, and a value that no longer fits the fields
    /// takes the field's default, so a box keeps loading after its plugin changed the fields.
    /// </summary>
    public static bool TryCompile(uint itemId, WiredBoxDescriptor descriptor, WiredNativeEditorConfiguration native, bool storedRow,
        out WiredConfiguration runtime)
    {
        runtime = new();
        var box = descriptor.Plugin!;

        if (itemId == 0 || native.Version != 2 || native.Category != descriptor.Category || !storedRow && native.NativeCode != descriptor.EditorCode) {
            return false;
        }

        native = native with { NativeCode = descriptor.EditorCode };

        if (box.Way == WiredEditorWay.Existing) {
            if (!TryCheckBorrowed(itemId, descriptor, ref native, storedRow)) {
                return false;
            }
        }
        else if (storedRow) {
            native = Fit(box, descriptor.Category, native);
        }
        else if (!Fits(box, descriptor.Category, native)) {
            return false;
        }

        if (!WiredNativeEditorProjection.WithinBounds(native)) {
            return false;
        }

        var furni = ImmutableDictionary<string, int>.Empty;
        var users = ImmutableDictionary<string, int>.Empty;

        if (native.FurniSourceTypes.Length > 0) {
            furni = furni.Add("items", native.FurniSourceTypes[0]);
        }
        else if (box.Field(WiredFieldKind.FurniPicker) != null) {
            furni = furni.Add("items", WiredSources.Selected);
        }

        if (native.UserSourceTypes.Length > 0) {
            users = users.Add("users", native.UserSourceTypes[0]);
        }

        var derived = new WiredConfiguration
        {
            IntParams = native.OwnedIntParams,
            Text = native.Text,
            SelectedItems = [.. native.PrimaryItems.Select(item => item.ItemId)],
            Delay = native.Delay ?? 0,
            FurniSources = furni,
            UserSources = users,
        };

        if (!WiredLegacyProtocol.IsWithinLimits(derived)) {
            return false;
        }

        runtime = derived.Bind(new(itemId, descriptor.CanonicalName, derived, native));

        return true;
    }

    /// <summary>Runs the checks of the borrowed box. A stored row that they refuse loads with the borrowed box's defaults.</summary>
    private static bool TryCheckBorrowed(uint itemId, WiredBoxDescriptor descriptor, ref WiredNativeEditorConfiguration native, bool storedRow)
    {
        var box = descriptor.Plugin!;

        if (!CanBorrow(descriptor.Category, box.Editor) || !WiredBoxRegistry.TryGet(box.Editor, out var borrowed)) {
            return false;
        }

        if (WiredNativeEditorProjection.TryCompile(itemId, borrowed, native with { NativeCode = borrowed.EditorCode }, out _, storedRow: storedRow)) {
            return true;
        }

        if (!storedRow) {
            return false;
        }

        native = WiredNativeEditorProjection.DefaultNative(borrowed) with { Category = descriptor.Category, NativeCode = descriptor.EditorCode };

        return WiredNativeEditorProjection.TryCompile(itemId, borrowed, native with { NativeCode = borrowed.EditorCode }, out _, storedRow: true);
    }

    private static bool Fits(WiredPluginDefinition box, WiredBoxCategory category, WiredNativeEditorConfiguration native)
    {
        var metadata = SaveMetadata(box);
        var text = box.Field(WiredFieldKind.Text);
        var picker = box.Field(WiredFieldKind.FurniPicker);
        var ints = native.OwnedIntParams;

        return !ints.IsDefault && ints.Length == box.Slots && ints.Select((value, slot) => FitsSlot(box, slot, value)).All(fits => fits)
            && native.Text != null && native.Text.Length <= (text?.Max ?? 0)
            && !native.PrimaryItems.IsDefault && native.PrimaryItems.Length <= (picker?.Max ?? 0) && native.PrimaryItems.All(item => !item.Wall)
            && native.SecondaryItems.IsDefaultOrEmpty && native.VariableIds.IsDefaultOrEmpty
            && SourcesFit(native.FurniSourceTypes, metadata.FurniAllowed) && SourcesFit(native.UserSourceTypes, metadata.UsersAllowed)
            && DelayFits(box, category, native.Delay);
    }

    private static WiredNativeEditorConfiguration Fit(WiredPluginDefinition box, WiredBoxCategory category, WiredNativeEditorConfiguration native)
    {
        var metadata = SaveMetadata(box);
        var text = box.Field(WiredFieldKind.Text);
        var picker = box.Field(WiredFieldKind.FurniPicker);
        var ints = native.OwnedIntParams.IsDefault ? [] : native.OwnedIntParams;
        int? delay = native.Delay is not int saved || box.Field(WiredFieldKind.Delay) == null || !WiredConfigurationLimits.IsDelay(saved) ? 0
            : WiredConfigurationLimits.IsEditorDelay(saved) ? saved : Math.Min(saved, WiredConfigurationLimits.EditorDelayPulses);

        return native with
        {
            OwnedIntParams = [.. Enumerable.Range(0, box.Slots).Select(slot => slot < ints.Length && FitsSlot(box, slot, ints[slot]) ? ints[slot] : metadata.OwnedDefaults[slot])],
            Text = text == null ? "" : (native.Text ?? "")[..Math.Min((native.Text ?? "").Length, text.Max)],
            PrimaryItems = picker == null || native.PrimaryItems.IsDefault ? [] : [.. native.PrimaryItems.Where(item => !item.Wall).Distinct().Take(picker.Max)],
            SecondaryItems = [],
            PrimarySent = 0,
            SecondarySent = 0,
            VariableIds = [],
            FurniSourceTypes = SourcesFit(native.FurniSourceTypes, metadata.FurniAllowed) ? native.FurniSourceTypes : metadata.FurniDefaults,
            UserSourceTypes = SourcesFit(native.UserSourceTypes, metadata.UsersAllowed) ? native.UserSourceTypes : metadata.UserDefaults,
            Delay = category == WiredBoxCategory.Action ? delay : null,
            Quantifier = category == WiredBoxCategory.Condition ? 0 : null,
            Filter = null,
            Inverse = null,
            SavedState = new(),
        };
    }

    private static bool DelayFits(WiredPluginDefinition box, WiredBoxCategory category, int? delay) => category == WiredBoxCategory.Action
        ? delay is int value && (box.Field(WiredFieldKind.Delay) == null ? value == 0 : WiredConfigurationLimits.IsEditorDelay(value))
        : delay == null;

    private static bool SourcesFit(ImmutableArray<int> sources, ImmutableArray<ImmutableArray<int>> allowed) =>
        !sources.IsDefault && sources.Length == allowed.Length && sources.Select((source, index) => allowed[index].Contains(source)).All(fits => fits);

    private static bool FitsSlot(WiredPluginDefinition box, int slot, int value) => SlotField(box, slot) is { } field
        ? value >= field.Min && value <= field.Max
        : value == 0;

    private static WiredPluginField? SlotField(WiredPluginDefinition box, int slot) => box.Fields.FirstOrDefault(field => field.HasSlot && field.Slot == slot);
}
