using System.Reflection;
using System.Text.RegularExpressions;

namespace Plus.Plugin.Testing;

internal enum WiredBoxKind
{
    Effect,
    Condition,
    Trigger,
}

/// <summary>A Wired box class of the plugin, as the plugin process finds it.</summary>
internal sealed record WiredBox(Type Class, WiredBoxKind Kind, string Name, HookContext Needs, int MatchSlot)
{
    /// <summary>The box of a class, or null. A class whose attribute does not fit its interface is left out with a warning, as in the plugin process.</summary>
    public static WiredBox? Of(Type type, Action<string> warn)
    {
        WiredBox? box = null;

        if (type.GetCustomAttribute<WiredEffectAttribute>() is { } effect) {
            box = new(type, WiredBoxKind.Effect, effect.Name, effect.Needs, -1);
        }
        else if (type.GetCustomAttribute<WiredConditionAttribute>() is { } condition) {
            box = new(type, WiredBoxKind.Condition, condition.Name, condition.Needs, -1);
        }
        else if (type.GetCustomAttribute<WiredTriggerAttribute>() is { } trigger) {
            box = new(type, WiredBoxKind.Trigger, trigger.Name, HookContext.None, trigger.MatchSlot);
        }

        var contract = box?.Kind switch
        {
            WiredBoxKind.Effect => typeof(IWiredEffect),
            WiredBoxKind.Condition => typeof(IWiredCondition),
            WiredBoxKind.Trigger => typeof(IWiredTrigger),
            _ => null,
        };

        if (contract == null || contract.IsAssignableFrom(type)) {
            return box;
        }

        warn($"{type.Name} has a Wired attribute but does not implement {contract.Name}. It is not added.");

        return null;
    }
}

/// <summary>The checks of the emulator for a Wired box that a plugin registers, except the built-in boxes whose editor a box may use.</summary>
internal static partial class WiredBoxRules
{
    private const int LastSlot = 15;
    private const int MostFields = 24;
    private const int MostOptions = 32;
    private const int LongestLabel = 100;
    private const int LongestBoxText = 1000;
    private const int MostPicks = 20;
    private const HookContext AllContext = (HookContext)255;

    /// <summary>The plugin process cannot send a field type that the SDK does not have.</summary>
    public static void CheckFields(WiredEditor? editor)
    {
        var fields = editor switch
        {
            ClientEditor client => client.Fields ?? [],
            FormEditor form => form.Fields ?? [],
            _ => [],
        };

        foreach (var field in fields) {
            if (field?.GetType().Assembly != typeof(WiredField).Assembly) {
                throw new InvalidOperationException($"The field {field?.GetType().Name ?? "null"} is not known to this plugin process.");
            }
        }
    }

    public static string? Refusal(WiredBox box, WiredEditor? editor)
    {
        if ((box.Needs & ~AllContext) != 0) {
            return "The box asks for a part of the room that is not known.";
        }

        var fields = editor switch
        {
            ExistingEditor => [],
            ClientEditor client => client.Fields ?? [],
            FormEditor form => form.Fields ?? [],
            _ => [],
        };

        if (box.MatchSlot != -1 && (box.Kind != WiredBoxKind.Trigger || !fields.Any(field => Slot(field) == box.MatchSlot))) {
            return "The key of a trigger must be the slot of one of its fields.";
        }

        return editor switch
        {
            ExistingEditor => null,
            ClientEditor client when !ComponentRule().IsMatch(client.Component ?? "") => "The editor name has 1 to 64 letters, digits, dots, hyphens and underscores.",
            _ => FieldsRefusal(box, fields),
        };
    }

    private static string? FieldsRefusal(WiredBox box, IReadOnlyList<WiredField> fields)
    {
        if (fields.Count > MostFields) {
            return $"A box has at most {MostFields} fields.";
        }

        var slots = new HashSet<int>();
        var single = new HashSet<Type>();

        foreach (var field in fields) {
            var options = field is ChoiceField choice ? choice.Options ?? [] : [];

            if ((field.Label ?? "").Length > LongestLabel || options.Any(option => (option ?? "").Length > LongestLabel)) {
                return $"A label has at most {LongestLabel} characters.";
            }

            if (Slot(field) is { } slot) {
                if (slot is < 0 or > LastSlot || !slots.Add(slot)) {
                    return $"Each number field has its own slot from 0 to {LastSlot}.";
                }

                var (min, max, value) = Range(field);

                if (field is ChoiceField && options.Count is 0 or > MostOptions || min > max || value < min || value > max) {
                    return $"The field '{field.Label}' has no valid range or default.";
                }

                continue;
            }

            if (!single.Add(field.GetType())) {
                return $"A box has at most one field of the kind {KindName(field)}.";
            }

            var refusal = field switch
            {
                TextField text when text.MaxLength is < 1 or > LongestBoxText => $"A text has 1 to {LongestBoxText} characters.",
                FurniPickerField picker when picker.Max is < 1 or > MostPicks => $"A box picks 1 to {MostPicks} furni.",
                DelayField when box.Kind != WiredBoxKind.Effect => "Only an effect has a delay.",
                _ => null,
            };

            if (refusal != null) {
                return refusal;
            }
        }

        return null;
    }

    /// <summary>The slot of a field that stores a number, or null.</summary>
    private static int? Slot(WiredField field) => field switch
    {
        NumberField number => number.Slot,
        CheckField check => check.Slot,
        ChoiceField choice => choice.Slot,
        TeamField team => team.Slot,
        _ => null,
    };

    /// <summary>The range and the default of a field that stores a number, as the emulator keeps them.</summary>
    private static (int Min, int Max, int Default) Range(WiredField field) => field switch
    {
        NumberField number => (number.Min, number.Max, number.Default),
        CheckField check => (0, 1, check.Default ? 1 : 0),
        ChoiceField choice => (0, (choice.Options?.Count ?? 0) - 1, choice.Default),
        _ => (1, 4, 1),
    };

    private static string KindName(WiredField field) => field.GetType().Name is var name && name.EndsWith("Field", StringComparison.Ordinal) ? name[..^"Field".Length] : field.GetType().Name;

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,64}\z")]
    private static partial Regex ComponentRule();
}
