using System.Collections.Immutable;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.Plugin.Protocol;

namespace Plus.HabboHotel.Items.Wired.Plugins;

/// <summary>One field of the editor of a plugin box. <see cref="Max"/> is the longest text of a text field and the most picks of a picker.</summary>
internal sealed record WiredPluginField(WiredFieldKind Kind, string Label, int Slot = -1, int Min = 0, int Max = 0, int Default = 0)
{
    public ImmutableArray<string> Options { get; init; } = [];

    public bool HasSlot => Kind is WiredFieldKind.Number or WiredFieldKind.Check or WiredFieldKind.Choice or WiredFieldKind.Team;
}

/// <summary>
/// A Wired box that a plugin brings, as the emulator keeps it. It stays while the plugin is off, so the furni stays a Wired box
/// and keeps its settings.
/// </summary>
/// <param name="Code">The editor code from the plugin range for a form or a client editor, or 0.</param>
internal sealed record WiredPluginDefinition(string Name, string PluginId, WiredBoxCategory Category, int Code = 0)
{
    public WiredEditorWay Way { get; init; } = WiredEditorWay.Form;

    /// <summary>The built-in box whose editor this box uses, or the name of the editor of the plugin's client part.</summary>
    public string Editor { get; init; } = "";

    public ImmutableArray<WiredPluginField> Fields { get; init; } = [];
    public WiredNeeds Needs { get; init; }

    /// <summary>An effect that runs when the conditions of its stack fail.</summary>
    public bool Else { get; init; }

    /// <summary>The number slot that must equal the key of a fired trigger, or -1 for any key.</summary>
    public int MatchSlot { get; init; } = -1;

    /// <summary>The first editor code of the plugin range in each of the trigger, action and condition code spaces.</summary>
    public const int FirstCode = 20000;

    public const int LastCode = 29999;

    /// <summary>The descriptor of the box for the Wired engine.</summary>
    public WiredBoxDescriptor Descriptor() => throw new NotImplementedException();
}
