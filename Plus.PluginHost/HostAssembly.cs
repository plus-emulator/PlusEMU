using Microsoft.Extensions.DependencyInjection;

namespace Plus.PluginHost;

internal static class HostAssembly
{
    public static IServiceProvider Empty() => new ServiceCollection().BuildServiceProvider();
}
