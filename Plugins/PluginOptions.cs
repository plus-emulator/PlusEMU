namespace Plus.Plugins;

/// <summary>The "Plugins" section of the configuration file. Every value has a default.</summary>
public sealed class PluginOptions
{
    public bool Enabled { get; set; } = true;
    public string Directory { get; set; } = "plugins";

    /// <summary>"single" runs all plugins in one process. "perPlugin" gives each plugin its own process.</summary>
    public string Mode { get; set; } = "single";

    public int MemoryLimitMb { get; set; } = 128;
    public int StartSeconds { get; set; } = 30;
    public int StopSeconds { get; set; } = 10;

    /// <summary>A handler that runs longer than this is reported as stuck, and its process is restarted.</summary>
    public int QueueStuckSeconds { get; set; } = 30;

    public int CallsPerSecond { get; set; } = 2000;
    public int CallsInFlight { get; set; } = 256;
    public int LargestMessageKb { get; set; } = 256;
    public int LogLinesPerMinute { get; set; } = 600;
    public int FirstRestartDelayMs { get; set; } = 500;
    public int LongestRestartDelayMs { get; set; } = 30_000;

    /// <summary>Switches the time limits off, so an author can stop in a debugger.</summary>
    public bool Debug { get; set; }
}

public enum PluginState
{
    /// <summary>The file cannot be used. The detail says why.</summary>
    Rejected,

    /// <summary>The owner switched the plugin off.</summary>
    Stopped,
    Starting,
    Active,

    /// <summary>The plugin process ended or is being replaced. The plugin comes back on its own.</summary>
    Restarting,

    /// <summary>The plugin could not start. The detail has the error.</summary>
    Failed,

    /// <summary>Plus switched the plugin off after repeated failures.</summary>
    Disabled,
}

/// <param name="Path">The file or folder in the plugins folder.</param>
/// <param name="Group">The name of the plugin process the plugin runs in.</param>
public sealed record PluginStatus(
    string Id,
    string Name,
    string Version,
    PluginState State,
    string Detail,
    string Path,
    string Group,
    int ProcessId,
    int Restarts,
    long Calls,
    long Failures,
    IReadOnlyList<string> Commands);
