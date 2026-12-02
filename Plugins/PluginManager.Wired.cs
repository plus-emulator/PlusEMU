namespace Plus.Plugins;

/// <summary>Wired boxes of plugins: their registration while a plugin starts, their live bindings, and the editor list for clients.</summary>
internal sealed partial class PluginManager : IWiredPluginLayer
{
    public bool TryWiredBinding(string box, out WiredBinding binding) => throw new NotImplementedException();

    /// <summary>Removes the kept Wired boxes of a plugin that the owner has uninstalled. A plugin that runs keeps them.</summary>
    public string Forget(string pluginId) => throw new NotImplementedException();
}
