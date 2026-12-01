using Microsoft.Extensions.DependencyInjection;

namespace Plus.Plugin;

/// <summary>
/// The entry class of a plugin. A plugin has exactly one class that derives from it.
/// The SDK finds the plugin's handlers, hooks, commands and Wired boxes by their interfaces and attributes.
/// </summary>
public abstract class PluginBase
{
    /// <summary>Adds the plugin's own services. Runs once, before anything else of the plugin.</summary>
    public virtual void Configure(IPluginBuilder builder) { }

    /// <summary>Runs on the plugin's queue when the plugin starts. Commands, handlers and settings are ready.</summary>
    public virtual ValueTask StartAsync(IPluginContext context, CancellationToken cancellation) => ValueTask.CompletedTask;

    /// <summary>Runs on the plugin's queue before the plugin stops. Player data is saved after it returns.</summary>
    public virtual ValueTask StopAsync(CancellationToken cancellation) => ValueTask.CompletedTask;
}

public interface IPluginBuilder
{
    PluginInfo Plugin { get; }

    /// <summary>The plugin's own container. Handler classes get their constructor parameters from it.</summary>
    IServiceCollection Services { get; }
}

public interface IPluginContext
{
    PluginInfo Plugin { get; }
    IServiceProvider Services { get; }
}

/// <summary>Hands work to the plugin's queue. A hook or a Wired box uses it for work that makes calls.</summary>
public interface IPluginQueue
{
    /// <summary>Runs the work on the plugin's queue later, after the work that waits there already.</summary>
    void Post(Func<CancellationToken, ValueTask> work);
}

/// <param name="DataDirectory">A folder that belongs to this plugin, for its own files.</param>
public sealed record PluginInfo(string Id, string Name, string Version, string DataDirectory);

/// <summary>A call to the emulator that did not succeed.</summary>
public sealed class PluginCallException : Exception
{
    public PluginCallException(CallError error, string message) : base(message) => Error = error;

    public CallError Error { get; }
}

public enum CallError
{
    NotFound = 1,
    Invalid = 2,
    RateLimited = 3,
    TooDeep = 4,
    Unavailable = 5,
    Failed = 7,
}
