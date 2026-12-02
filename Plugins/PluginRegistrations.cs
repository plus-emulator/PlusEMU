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
internal sealed class PluginRegistrations(IPluginRegistrationStore store)
{
    /// <summary>Fills the Wired registry with the boxes in the rows. It runs before the furniture definitions load.</summary>
    public static int Fill(IReadOnlyList<PluginRegistrationRow> rows) => throw new NotImplementedException();

    /// <summary>Checks and keeps the boxes of a plugin. Each outcome has the editor code as its value. Added has the names that are new.</summary>
    public (RegistrationOutcome[] Outcomes, IReadOnlyList<string> Added) Register(string pluginId, IReadOnlyList<WiredBoxSpec> boxes) =>
        throw new NotImplementedException();

    /// <summary>Removes every kept box of a plugin, from the rows and from the Wired registry.</summary>
    public int Forget(string pluginId) => throw new NotImplementedException();

    public IReadOnlyList<WiredPluginDefinition> Boxes => throw new NotImplementedException();

    internal IPluginRegistrationStore Store => store;
}
