using Plus.Plugin.Protocol;

namespace Plus.Plugins;

/// <summary>Furni interactions, balls and furniture rows of plugins.</summary>
internal sealed partial class PluginManager
{
    /// <summary>False when no running plugin serves the furni interaction.</summary>
    public bool TryFurniBinding(string interaction, out WiredBinding binding) => throw new NotImplementedException();

    /// <summary>Takes the furni interactions, balls and furniture rows of a plugin that starts.</summary>
    private byte[] RegisterFurni(Entry member, FurniRegistration registration) => throw new NotImplementedException();

    /// <summary>Takes new numbers for the balls of a plugin, after a setting of the plugin changed.</summary>
    private byte[] TuneBalls(Entry member, BallList list) => throw new NotImplementedException();
}
