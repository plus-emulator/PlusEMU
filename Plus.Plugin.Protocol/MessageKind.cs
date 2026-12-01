namespace Plus.Plugin.Protocol;

internal enum MessageKind : byte
{
    Hello = 1,
    Welcome = 2,
    PluginLoaded = 3,
    Register = 10,
    RegisterResult = 11,
    Invoke = 20,
    InvokeResult = 21,
    Hook = 30,
    HookResult = 31,
    Call = 40,
    CallResult = 41,
    Ping = 50,
    Pong = 51,
    Running = 52,
    Log = 53,
    Fatal = 54,
    Stuck = 55,
    HandlerFailed = 56,
    Shutdown = 60,
}

internal enum RegistrationKind : byte
{
    Command = 1,
    Setting = 2,
    Text = 3,
}

internal enum InvokeKind : byte
{
    Start = 1,
    Stop = 2,
    Command = 3,
    SettingChanged = 4,
    TextChanged = 5,
}

internal enum CallKind : ushort
{
    PlayerWhisper = 1,
    PlayerAlert = 2,
}

internal enum CallStatus : byte
{
    Ok = 0,
    NotFound = 1,
    Invalid = 2,
    RateLimited = 3,
    TooDeep = 4,
    Unavailable = 5,
    AlreadyDone = 6,
    Failed = 7,
}

internal enum HookStatus : byte
{
    Answered = 0,
    Failed = 1,
    Unknown = 2,
}

internal enum PluginLogLevel : byte
{
    Debug = 0,
    Information = 1,
    Warning = 2,
    Error = 3,
}
