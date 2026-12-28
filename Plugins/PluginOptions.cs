using Plus.Core.Processes;

namespace Plus.Plugins;

/// <summary>The "Plugins" section of the configuration file. Every value has a default.</summary>
public sealed class PluginOptions
{
    public bool Enabled { get; set; } = true;
    public string Directory { get; set; } = "plugins";

    /// <summary>The start list that Plus Manager writes for marketplace plugins. The path is relative to the plugins folder. The emulator only reads the file.</summary>
    public string StartList { get; set; } = "../marketplace/managed.json";

    /// <summary>"single" runs all plugins in one process. "perPlugin" gives each plugin its own process.</summary>
    public string Mode { get; set; } = "single";

    /// <summary>The memory of a plugin process, .NET itself included. The process gets <see cref="MemoryPerPluginMb"/> more for each plugin in it.</summary>
    public int MemoryLimitMb { get; set; } = 128;

    public int MemoryPerPluginMb { get; set; } = 32;
    public int StartSeconds { get; set; } = 30;
    public int StopSeconds { get; set; } = 10;

    /// <summary>A handler that runs longer than this is reported as stuck, and its process is restarted.</summary>
    public int QueueStuckSeconds { get; set; } = 30;

    public int CallsPerSecond { get; set; } = 2000;
    public int CallsInFlight { get; set; } = 256;
    public int LargestMessageKb { get; set; } = 256;
    public int LogLinesPerMinute { get; set; } = 600;
    /// <summary>How often a plugin saves the player data that changed, in milliseconds.</summary>
    public int PlayerDataSaveMs { get; set; } = 5000;

    /// <summary>The events that the emulator keeps for one plugin that is slow, restarts or has not saved yet. A plugin that falls further behind is stopped.</summary>
    public int EventBuffer { get; set; } = 20_000;

    public int FirstRestartDelayMs { get; set; } = RestartDelay.DefaultFirstMs;
    public int LongestRestartDelayMs { get; set; } = RestartDelay.DefaultLongestMs;

    /// <summary>How long the game waits for one answer of a plugin, in microseconds.</summary>
    public int HookMicroseconds { get; set; } = 2000;

    /// <summary>The time all plugin answers in one room may take together, per 50 milliseconds, in microseconds.</summary>
    public int RoomHookBudgetMicroseconds { get; set; } = 4000;

    /// <summary>The time all plugin answers for one player outside a room may take together, per second, in microseconds.</summary>
    public int PlayerHookBudgetMicroseconds { get; set; } = 10_000;

    /// <summary>The time the game may wait for one plugin process in all rooms together, per 50 milliseconds, in microseconds.</summary>
    public int ProcessHookBudgetMicroseconds { get; set; } = 20_000;

    /// <summary>After this many answers in a row that came too late, the game stops waiting for that process until it answers a ping.</summary>
    public int HookTimeoutsBeforeSkip { get; set; } = 3;

    /// <summary>A process that does not answer a ping in this time is restarted.</summary>
    public int PingSeconds { get; set; } = 5;

    /// <summary>The largest number of database connections that plugin storage uses. They are not taken from the hotel's pool.</summary>
    public int StoragePoolSize { get; set; } = 8;

    /// <summary>A storage query that runs longer than this is stopped.</summary>
    public int StorageStatementSeconds { get; set; } = 5;

    /// <summary>How long one change of a plugin table may take when a plugin starts, for example a new index on a large table.</summary>
    public int StorageSchemaSeconds { get; set; } = 900;

    /// <summary>How long a once-only key is kept, unless the plugin keeps it for ever.</summary>
    public int OnceKeyDays { get; set; } = 90;

    /// <summary>Messages that one player may send to plugins per second. The ready signal of the client does not count.</summary>
    public int ClientMessagesPerSecond { get; set; } = 10;

    /// <summary>How long a stop with an operation number keeps a plugin off when no version runs after it.</summary>
    internal TimeSpan StopHolds { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Switches the time limits off, so an author can stop in a debugger.</summary>
    public bool Debug { get; set; }

    /// <summary>A room copy of a plugin keeps furni that can be exchanged for currency and limited furni. They are left out by default.</summary>
    public bool CopyKeepsValuables { get; set; }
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
    IReadOnlyList<string> Commands)
{
    /// <summary>The fixed word for the detail.</summary>
    public ReasonCode Reason { get; init; }

    /// <summary>Answers that came in time.</summary>
    public long HooksAnswered { get; init; }

    /// <summary>Answers that did not come in time.</summary>
    public long HookTimeouts { get; init; }

    /// <summary>Questions that were not asked: the plugin was down, silent, or a time budget was used up.</summary>
    public long HooksSkipped { get; init; }

    /// <summary>Lossy events, such as steps, that were not sent because the plugin did not take events at that moment.</summary>
    public long EventsDropped { get; init; }

    /// <summary>Events that wait to be sent to the plugin, for example while it restarts.</summary>
    public int EventsWaiting { get; init; }

    /// <summary>Events that the plugin got and has not confirmed with a save of its player data.</summary>
    public int EventsUnsaved { get; init; }

    /// <summary>Events that the plugin process took and has not handled yet.</summary>
    public long EventsInProcess { get; init; }

    /// <summary>The <c>messages</c> number of the manifest. A client part with another number is not used.</summary>
    public int Messages { get; init; }

    /// <summary>Players who are online and whose client part of this plugin is ready.</summary>
    public int ClientPartsReady { get; init; }

    /// <summary>Messages from client parts that reached the plugin.</summary>
    public long MessagesIn { get; init; }

    /// <summary>Messages of the plugin that reached a client.</summary>
    public long MessagesOut { get; init; }

    /// <summary>Messages in either direction that failed a check and were dropped.</summary>
    public long MessagesDropped { get; init; }

    /// <summary>Ready signals with another <c>messages</c> number than the manifest.</summary>
    public long ReadyRefused { get; init; }

    /// <summary>Error reports of client parts, and the last few of them, newest last.</summary>
    public long ClientErrorCount { get; init; }

    public IReadOnlyList<string> ClientErrors { get; init; } = [];
}
