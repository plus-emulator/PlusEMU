using System.Collections.Immutable;
using System.Text.Json;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Plugins;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

/// <summary>One kept registration of a plugin. The definition is JSON.</summary>
/// <param name="Kind">effect, condition, trigger, interaction or ball.</param>
/// <param name="EditorWay">1 existing editor, 2 described form, 3 own client editor. 0 for what is no box.</param>
internal sealed record PluginRegistrationRow(string Name, string PluginId, string Kind, int EditorWay, int EditorCode, string Definition);

/// <summary>Keeps what plugins registered, also while a plugin is off, until the owner removes it.</summary>
internal interface IPluginRegistrationStore
{
    IReadOnlyList<PluginRegistrationRow> Load();

    /// <summary>Adds the row or replaces the row with the same name. It notes when the name was seen first and last.</summary>
    void Save(PluginRegistrationRow row);

    /// <summary>Removes the rows of a plugin and returns how many there were.</summary>
    int Forget(string pluginId);
}

/// <summary>
/// The Wired boxes of plugins: it checks a registration, gives a box its editor code, keeps the row and puts the box in the Wired registry.
/// A code is never given twice while its row exists.
/// </summary>
internal sealed partial class PluginRegistrations(IPluginRegistrationStore store)
{
    private const int LongestComponent = 64;

    private readonly Lock _gate = new();

    // Loaded rooms keep the boxes of a forgotten plugin with their codes until they load again, so those codes are not given again while the hotel runs.
    private readonly HashSet<(string Kind, int Code)> _retired = [];

    /// <summary>
    /// Fills the Wired registry with the boxes in the rows, and the furni table of plugins with the interactions and balls.
    /// It runs before the furniture definitions load.
    /// </summary>
    public static int Fill(IReadOnlyList<PluginRegistrationRow> rows)
    {
        var filled = FillFurni(rows);

        foreach (var row in rows) {
            if (Read(row) is { } box) {
                WiredBoxRegistry.AddPlugin(box.Descriptor());
                filled++;
            }
        }

        return filled;
    }

    /// <summary>Checks and keeps the boxes of a plugin. Each outcome has the editor code as its value. Added has the names that are new.</summary>
    public (RegistrationOutcome[] Outcomes, IReadOnlyList<string> Added) Register(string pluginId, IReadOnlyList<WiredBoxSpec> boxes)
    {
        var outcomes = new RegistrationOutcome[boxes.Count];
        var added = new List<string>();

        lock (_gate) {
            var rows = store.Load().ToDictionary(row => row.Name, StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < boxes.Count; i++) {
                rows.TryGetValue(boxes[i].Name, out var known);

                if (Refusal(pluginId, boxes[i], known) is { } refusal) {
                    outcomes[i] = new(false, refusal, "");

                    continue;
                }

                var box = Definition(pluginId, boxes[i], known, rows.Values);
                var row = new PluginRegistrationRow(box.Name, pluginId, KindName(box.Category), (int)box.Way, box.Code, JsonSerializer.Serialize(box));
                store.Save(row);
                rows[box.Name] = row;
                WiredBoxRegistry.AddPlugin(box.Descriptor());
                outcomes[i] = new(true, "", box.EditorCode.ToString(System.Globalization.CultureInfo.InvariantCulture));

                if (known == null) {
                    added.Add(box.Name);
                }
            }
        }

        return (outcomes, added);
    }

    /// <summary>The names of the kept boxes, interactions and balls of a plugin. Names are compared without case.</summary>
    public IReadOnlyCollection<string> NamesOf(string pluginId)
    {
        lock (_gate) {
            return store.Load().Where(row => row.PluginId == pluginId).Select(row => row.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Removes every kept box, interaction and ball of a plugin, from the rows, the Wired registry and the furni table of plugins.</summary>
    public int Forget(string pluginId)
    {
        lock (_gate) {
            _retired.UnionWith(store.Load().Where(row => row.PluginId == pluginId && row.EditorCode > 0).Select(row => (row.Kind, row.EditorCode)));
            var removed = store.Forget(pluginId);

            foreach (var name in WiredBoxRegistry.Plugins.Values.Where(box => box.PluginId == pluginId).Select(box => box.CanonicalName).ToList()) {
                WiredBoxRegistry.RemovePlugin(name);
            }

            ForgetFurni(pluginId);

            return removed;
        }
    }

    public IReadOnlyList<WiredPluginDefinition> Boxes => [.. WiredBoxRegistry.Plugins.Values.Select(box => box.Plugin!).OrderBy(box => box.Name, StringComparer.Ordinal)];

    internal IPluginRegistrationStore Store => store;

    private WiredPluginDefinition Definition(string pluginId, in WiredBoxSpec spec, PluginRegistrationRow? known, IEnumerable<PluginRegistrationRow> rows)
    {
        var category = CategoryOf(spec.Kind);
        var code = known?.EditorCode ?? 0;

        if (spec.Way != WiredEditorWay.Existing && code == 0) {
            var kind = KindName(category);
            var taken = rows.Where(row => row.Kind == kind).Select(row => row.EditorCode)
                .Concat(_retired.Where(retired => retired.Kind == kind).Select(retired => retired.Code)).ToHashSet();
            code = Enumerable.Range(WiredPluginDefinition.FirstCode, WiredPluginDefinition.LastCode - WiredPluginDefinition.FirstCode + 1).First(free => !taken.Contains(free));
        }

        return new(spec.Name, pluginId, category, code)
        {
            Way = spec.Way,
            Editor = spec.Way == WiredEditorWay.Form ? "" : spec.Editor,
            Fields = spec.Way == WiredEditorWay.Existing ? [] : [.. spec.Fields.Select(Field)],
            Needs = (WiredNeeds)spec.Needs,
            Else = spec.Else,
            MatchSlot = spec.MatchSlot,
        };
    }

    private static WiredPluginField Field(WiredFieldSpec spec) => spec.Kind switch
    {
        WiredFieldKind.Check => new(spec.Kind, spec.Label, spec.Slot, 0, 1, spec.Default),
        WiredFieldKind.Choice => new(spec.Kind, spec.Label, spec.Slot, 0, spec.Options.Length - 1, spec.Default) { Options = [.. spec.Options] },
        WiredFieldKind.Team => new(spec.Kind, spec.Label, spec.Slot, 1, 4, spec.Default),
        WiredFieldKind.Number => new(spec.Kind, spec.Label, spec.Slot, spec.Min, spec.Max, spec.Default),
        WiredFieldKind.Text or WiredFieldKind.FurniPicker => new(spec.Kind, spec.Label, -1, 0, spec.Max),
        _ => new(spec.Kind, spec.Label),
    };

    private static string? Refusal(string pluginId, WiredBoxSpec spec, PluginRegistrationRow? known)
    {
        if (WiredBoxRegistry.PluginNameRefusal(pluginId, spec.Name) is { } name) {
            return name;
        }

        if (!Enum.IsDefined(spec.Kind) || !Enum.IsDefined(spec.Way)) {
            return "This kind of box or editor is not known.";
        }

        var category = CategoryOf(spec.Kind);

        if (known != null && (known.PluginId != pluginId || known.Kind != KindName(category))) {
            return "A box keeps its kind. The owner can remove the old box with 'plugins forget'.";
        }

        if ((spec.Needs & ~(int)WiredNeeds.All) != 0) {
            return "The box asks for a part of the room that is not known.";
        }

        if (spec.Else && spec.Kind != WiredBoxKind.Effect) {
            return "Only an effect can run when the conditions fail.";
        }

        if (spec.MatchSlot != -1 && (spec.Kind != WiredBoxKind.Trigger || !spec.Fields.Any(field => HasSlot(field.Kind) && field.Slot == spec.MatchSlot))) {
            return "The key of a trigger must be the slot of one of its fields.";
        }

        return spec.Way switch
        {
            WiredEditorWay.Existing => WiredPluginEditor.CanBorrow(category, spec.Editor) ? null : $"The editor of '{spec.Editor}' cannot be used by a box of this kind.",
            WiredEditorWay.Client when !ComponentName().IsMatch(spec.Editor) => $"The editor name has 1 to {LongestComponent} letters, digits, dots, hyphens and underscores.",
            _ => FieldsRefusal(spec),
        };
    }

    private static string? FieldsRefusal(WiredBoxSpec spec)
    {
        if (spec.Fields.Length > WiredLimits.MostFields) {
            return $"A box has at most {WiredLimits.MostFields} fields.";
        }

        var slots = new HashSet<int>();
        var single = new HashSet<WiredFieldKind>();

        foreach (var field in spec.Fields) {
            if (!Enum.IsDefined(field.Kind)) {
                return "This kind of field is not known.";
            }

            if (field.Label.Length > WiredLimits.LongestLabel || field.Options.Any(option => option.Length > WiredLimits.LongestLabel)) {
                return $"A label has at most {WiredLimits.LongestLabel} characters.";
            }

            if (HasSlot(field.Kind)) {
                if (field.Slot is < 0 or > WiredLimits.LastSlot || !slots.Add(field.Slot)) {
                    return $"Each number field has its own slot from 0 to {WiredLimits.LastSlot}.";
                }

                var shaped = Field(field);

                if (field.Kind == WiredFieldKind.Choice && field.Options.Length is 0 or > WiredLimits.MostOptions || shaped.Min > shaped.Max
                    || field.Default < shaped.Min || field.Default > shaped.Max) {
                    return $"The field '{field.Label}' has no valid range or default.";
                }

                continue;
            }

            if (!single.Add(field.Kind)) {
                return $"A box has at most one field of the kind {field.Kind}.";
            }

            var refusal = field.Kind switch
            {
                WiredFieldKind.Text when field.Max is < 1 or > WiredLimits.LongestBoxText => $"A text has 1 to {WiredLimits.LongestBoxText} characters.",
                WiredFieldKind.FurniPicker when field.Max is < 1 or > WiredLimits.MostPicks => $"A box picks 1 to {WiredLimits.MostPicks} furni.",
                WiredFieldKind.Delay when spec.Kind != WiredBoxKind.Effect => "Only an effect has a delay.",
                _ => null,
            };

            if (refusal != null) {
                return refusal;
            }
        }

        return null;
    }

    private static WiredPluginDefinition? Read(PluginRegistrationRow row)
    {
        if (row.Kind is not ("effect" or "condition" or "trigger")) {
            return null;
        }

        try {
            return JsonSerializer.Deserialize<WiredPluginDefinition>(row.Definition) is { } box && box.Name == row.Name && box.PluginId == row.PluginId
                ? box with { Code = row.EditorCode, Fields = box.Fields.IsDefault ? [] : box.Fields }
                : null;
        }
        catch (JsonException) {
            return null;
        }
    }

    private static bool HasSlot(WiredFieldKind kind) => kind is WiredFieldKind.Number or WiredFieldKind.Check or WiredFieldKind.Choice or WiredFieldKind.Team;

    private static WiredBoxCategory CategoryOf(WiredBoxKind kind) => kind switch
    {
        WiredBoxKind.Condition => WiredBoxCategory.Condition,
        WiredBoxKind.Trigger => WiredBoxCategory.Trigger,
        _ => WiredBoxCategory.Action,
    };

    private static string KindName(WiredBoxCategory category) => category switch
    {
        WiredBoxCategory.Condition => "condition",
        WiredBoxCategory.Trigger => "trigger",
        _ => "effect",
    };

    [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Za-z0-9._-]{1,64}\z")]
    private static partial System.Text.RegularExpressions.Regex ComponentName();
}
