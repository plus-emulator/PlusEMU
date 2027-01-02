using System.Text.Json;

namespace Plus.Plugins;

/// <summary>
/// The fixed words for a program that reads the status of a plugin. The status writes a word in lower case with underscores.
/// The words are part of the contract with Plus Manager. The page rcon-commands.md of the author guide lists them.
/// </summary>
public enum ReasonCode
{
    None,

    // Why a command was refused.
    StopUnknown,
    StopEnded,
    NotAStop,
    OperationUnknown,
    CallsStillRun,
    RunsOtherFiles,
    PluginsSwitchedOff,
    EmulatorStops,
    EmulatorError,

    // How a stop went.
    Stopped,
    Cancelled,
    CallsStillRunAfterStop,
    SaveRefused,
    ProcessEndedInSave,
    StopCodeSaveRefused,
    StopCodeSaveRefusedNotBack,
    EventsDropped,

    // Why an operation that was done is no longer true.
    EndedRuns,
    EndedOldVersionBack,
    EndedStaysOff,
    EndedCallsStillRun,
    EndedOldVersionFailed,
    EndedWasOff,
    EndedTakenOver,
    EndedNotRunning,
    NewVersionRan,

    // Why the files may not start.
    ListMissing,
    ListBroken,
    ListNotNamed,
    ListOff,
    ListBlocked,
    ListRefused,
    OtherMarker,
    OtherFiles,
    SpecialFile,
    HoldsLink,
    InvalidFileName,
    NotInFolder,
    NoPluginFile,
    UnreadableFile,
    InvalidManifest,
    ReservedId,
    NeedsNewerSdk,
    IdTaken,
    OtherId,
    FilesNotCopied,
    SwitchedOffByOwner,

    // What went wrong with the plugin or its process.
    PluginError,
    StartTimeout,
    FellBehind,
    PluginStuck,
    MemoryLimit,
    ProcessNotStarted,
    ProcessNoAnswer,
    ProcessEnded,
    ProcessStopped,
    OtherProtocol,
    ProtocolBroken,
    SwitchedOffAfterCrashes,

    // Why a purge keeps something.
    InUse,
    NoRecord,
    RecordOtherInstallation,
    ChangedSince,
    WildcardRight,
    HotelKeys,
    OtherFolder,
    NoRule,
    CouldNotRemove,

    // Why a purge was refused.
    PurgeUnavailable,
    NotSwitchedOff,
    PluginRuns,
    ListOtherInstallation,
    PurgeRuns,
    PurgeUnfinished,
    PurgeUnknown,
    PurgeCancelled,
    PurgeReplaced,
    PurgeOver,
    PurgeBegun,
    CodeWrong,
    CodeOld,
    PlanOutdated,
    PurgesUnread,

    // How a purge goes.
    PurgeStepFailed,
    NotForgotten,
    RowsAdded,
}

/// <summary>Why something is as it is: a fixed word for a program and a text for a person.</summary>
internal sealed record PluginReason(ReasonCode Code, string Text)
{
    public static PluginReason None { get; } = new(ReasonCode.None, "");

    /// <summary>The installation whose purge left something, or 0.</summary>
    public long UnfinishedInstall { get; private init; }

    public static PluginReason Unfinished(long install, string text) => new(ReasonCode.PurgeUnfinished, text) { UnfinishedInstall = install };

    public static string Word(ReasonCode code) => code == ReasonCode.None ? "" : JsonNamingPolicy.SnakeCaseLower.ConvertName(code.ToString());
}
