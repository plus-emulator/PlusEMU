using Plus.Plugin.Protocol;

namespace Plus.Plugins;

internal sealed partial class PluginRegistrations
{
    /// <summary>
    /// Checks and keeps the furni interactions and balls of a plugin, and puts them in the furni table of plugins.
    /// Added has the names that are new.
    /// </summary>
    public (RegistrationOutcome[] Interactions, RegistrationOutcome[] Balls, IReadOnlyList<string> Added) RegisterFurni(string pluginId,
        IReadOnlyList<FurniInteractionSpec> interactions, IReadOnlyList<BallSpec> balls) => throw new NotImplementedException();

    /// <summary>New numbers for balls that the plugin registered before. Any other name is refused.</summary>
    public RegistrationOutcome[] TuneBalls(string pluginId, IReadOnlyList<BallSpec> balls) => throw new NotImplementedException();
}
