using System.Collections.Frozen;
using System.Collections.Immutable;

namespace Plus.HabboHotel.Items.Wired.Ui;

/// <summary>The fixed rules of Wired UI: the UI furni, the save checks, the input names and the limits we chose.</summary>
public static class WiredUiRules
{
    public const string InputTrigger = "wf_trg_ui_input";
    public const string ClosedTrigger = "wf_trg_ui_closed";
    public const string IsOpenCondition = "wf_cnd_ui_is_open";
    public const string NotOpenCondition = "wf_cnd_ui_not_open";
    public const string OpenAction = "wf_act_open_ui";
    public const string CloseAction = "wf_act_close_ui";
    public const string RequireUiFurniture = "wiredfurni.error.require_ui_furniture";
    public const string InputsInvalid = "wiredfurni.error.ui.inputs_invalid";

    public const int MaxTitle = 80;
    public const int MaxBody = 2000;
    public const int MaxButton = 40;
    public const int MaxGroup = 64;
    public const int MaxKeyEntries = 41;
    public const int MaxTriggerInputs = 10;

    // Our safety cap: a held key repeats about 8 times a second, so more than this in one second is dropped without a reply.
    public const int InputsPerSecond = 20;

    // A condition with no users to check is false.
    public const bool NoUsersMatch = false;

    public static readonly ImmutableArray<string> UiBoxes = [InputTrigger, ClosedTrigger, IsOpenCondition, NotOpenCondition, OpenAction, CloseAction];

    private static readonly FrozenDictionary<string, WiredUiWindowType> Furni = new Dictionary<string, WiredUiWindowType>
    {
        ["wf_ui_notification"] = WiredUiWindowType.Notification,
        ["wf_ui_warning"] = WiredUiWindowType.Warning,
        ["wf_ui_confirmation"] = WiredUiWindowType.Confirmation,
        ["wf_ui_keyboard"] = WiredUiWindowType.Keyboard
    }.ToFrozenDictionary(StringComparer.Ordinal);

    // The 41 keys the keyboard editor offers: 0-9, A-Z without T (it focuses the chat), Enter, Space and the arrows.
    private static readonly FrozenDictionary<int, string> KeyNames = new Dictionary<int, string>
    {
        [13] = "key_enter",
        [32] = "key_space",
        [37] = "key_left",
        [38] = "key_up",
        [39] = "key_right",
        [40] = "key_down"
    }.Concat(Enumerable.Range('0', 10).Select(code => KeyValuePair.Create(code, "key_" + (char)code)))
        .Concat(Enumerable.Range('A', 26).Where(code => code != 'T').Select(code => KeyValuePair.Create(code, "key_" + char.ToLowerInvariant((char)code))))
        .ToFrozenDictionary();

    // With Bind WASD on, these keys send the arrows, so they are no inputs of their own.
    private static readonly FrozenSet<int> Wasd = FrozenSet.Create<int>('W', 'A', 'S', 'D');

    private static readonly ImmutableArray<int> DefaultKeys = [37, 38, 39, 40, 32];

    public static bool IsUiFurni(Item item) => item.Definition?.InteractionType == InteractionType.WiredUi && TypeOf(item.Definition.ItemName) != null;

    public static WiredUiWindowType? TypeOf(string classname) => Furni.TryGetValue(classname, out var type) ? type : null;

    public static WiredUiWindow? DefaultWindow(uint furniId, string classname) => TypeOf(classname) switch
    {
        WiredUiWindowType.Notification => new(furniId, "", "", new WiredUiNotification("", "")),
        WiredUiWindowType.Warning => new(furniId, "", "", new WiredUiWarning("", "", null)),
        WiredUiWindowType.Confirmation => new(furniId, "", "", new WiredUiConfirmation("", "", "")),
        WiredUiWindowType.Keyboard => new(furniId, "", "", new WiredUiKeyboard(DefaultKeys, true, true)),
        _ => null
    };

    /// <summary>The answer before the block is read: rights come first, then the furni must be a UI furni of the room.</summary>
    public static WiredUiSaveResult? Admission(bool canModify, bool uiFurniInRoom) =>
        !canModify ? WiredUiSaveResult.NoRights : !uiFurniInRoom ? WiredUiSaveResult.NotInRoom : null;

    /// <summary>
    /// The answer to a save read in the furni's own layout. The checks run in this order: type, title, body, buttons, group length,
    /// group characters, keys.
    /// </summary>
    public static WiredUiSaveResult Check(WiredUiWindowType furniType, short sentType, WiredUiWindow window)
    {
        if (sentType != (short)furniType) {
            return WiredUiSaveResult.TypeMismatch;
        }

        if (window.Title.Length > MaxTitle) {
            return WiredUiSaveResult.TitleTooLong;
        }

        if (Body(window.Content) is { Length: > MaxBody }) {
            return WiredUiSaveResult.BodyTooLong;
        }

        if (Buttons(window.Content).Any(button => button.Length > MaxButton)) {
            return WiredUiSaveResult.ButtonTooLong;
        }

        var group = Group(window.Group);

        if (group.Length > MaxGroup) {
            return WiredUiSaveResult.GroupTooLong;
        }

        if (!group.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_')) {
            return WiredUiSaveResult.GroupInvalid;
        }

        return window.Content is WiredUiKeyboard keyboard
            && (keyboard.Keys.IsEmpty || keyboard.Keys.Distinct().Count() != keyboard.Keys.Length || keyboard.Keys.Any(key => !KeyNames.ContainsKey(key)))
                ? WiredUiSaveResult.KeysInvalid : WiredUiSaveResult.Ok;
    }

    // A group of only spaces is saved as no group.
    public static string Group(string sent) => sent.Trim(' ');

    /// <summary>The window as it is stored: its texts through the word filter, its group trimmed and never filtered.</summary>
    public static WiredUiWindow Stored(WiredUiWindow window, Func<string, string> filter) => window with
    {
        Group = Group(window.Group),
        Title = filter(window.Title),
        Content = window.Content switch
        {
            WiredUiNotification notification => new WiredUiNotification(filter(notification.Body), filter(notification.Primary)),
            WiredUiWarning warning => new WiredUiWarning(filter(warning.Body), filter(warning.Primary), warning.Secondary is { } secondary ? filter(secondary) : null),
            WiredUiConfirmation confirmation => new WiredUiConfirmation(filter(confirmation.Body), filter(confirmation.Primary), filter(confirmation.Secondary)),
            var other => other
        }
    };

    public static bool IsDialog(WiredUiWindow window) => window.Type is WiredUiWindowType.Notification or WiredUiWindowType.Warning or WiredUiWindowType.Confirmation;

    /// <summary>The short input names a window takes, as the client sends them. A keyboard has no <c>close</c>.</summary>
    public static IEnumerable<string> Inputs(WiredUiWindow window) => window.Content switch
    {
        WiredUiNotification => ["close", "primary"],
        WiredUiWarning { Secondary: null } => ["close", "primary"],
        WiredUiWarning or WiredUiConfirmation => ["close", "primary", "secondary"],
        WiredUiKeyboard keyboard => keyboard.Keys.Where(key => !(keyboard.BindWasd && Wasd.Contains(key)))
            .Select(key => KeyNames.GetValueOrDefault(key)).OfType<string>(),
        WiredUiCutscene cutscene => cutscene.Options.Select(option => option.Id),
        _ => []
    };

    public static bool Accepts(WiredUiWindow window, string input) => Inputs(window).Contains(input, StringComparer.Ordinal);

    /// <summary>The full input name a UI Input trigger lists: the window type's prefix, a dot and the short name.</summary>
    public static string FullName(WiredUiWindow window, string input) => window.Content switch
    {
        WiredUiNotification => "notification.",
        WiredUiWarning => "warning.",
        WiredUiConfirmation => "confirmation.",
        WiredUiKeyboard => "keyboard.",
        WiredUiCutscene cutscene => "cutscene." + cutscene.Id + ".",
        _ => ""
    } + input;

    /// <summary>The room's input list: every input of every UI furni in the room, once each, sorted A-Z.</summary>
    public static ImmutableArray<string> RoomInputs(IEnumerable<WiredUiWindow> windows) =>
        [.. windows.SelectMany(window => Inputs(window).Select(input => FullName(window, input))).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>The UI Input trigger takes 1 to 10 different names joined by TAB, each one in the room's input list.</summary>
    public static bool ValidTriggerInputs(string text, IReadOnlyCollection<string> roomInputs)
    {
        var names = TriggerInputs(text);

        return names.Length is > 0 and <= MaxTriggerInputs && names.Distinct(StringComparer.Ordinal).Count() == names.Length
            && names.All(name => roomInputs.Contains(name));
    }

    public static string[] TriggerInputs(string text) => text.Split('\t');

    // A guess until it is checked: the listened inputs are the union of the names of every UI Input trigger in the room.
    public static ImmutableArray<string> ListenedInputs(IEnumerable<string> triggerTexts) =>
        [.. triggerTexts.SelectMany(TriggerInputs).Where(name => name.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    private static string? Body(WiredUiContent content) => content switch
    {
        WiredUiNotification notification => notification.Body,
        WiredUiWarning warning => warning.Body,
        WiredUiConfirmation confirmation => confirmation.Body,
        _ => null
    };

    private static IEnumerable<string> Buttons(WiredUiContent content) => content switch
    {
        WiredUiNotification notification => [notification.Primary],
        WiredUiWarning warning => warning.Secondary is { } secondary ? [warning.Primary, secondary] : [warning.Primary],
        WiredUiConfirmation confirmation => [confirmation.Primary, confirmation.Secondary],
        _ => []
    };
}
