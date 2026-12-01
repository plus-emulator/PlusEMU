namespace Plus.Plugin.Protocol;

internal readonly record struct Hello(int Protocol, string Runtime, int ProcessId) : IWireMessage<Hello>
{
    public static MessageKind Wire => MessageKind.Hello;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static Hello Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct HostLimits(int QueueStuckSeconds, int LogLinesPerMinute, int StartSeconds, bool Debug) : IWireBody<HostLimits>
{
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static HostLimits Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct PluginLoad(ushort Index, string Id, string Version, string AssemblyPath, string DataDirectory) : IWireBody<PluginLoad>
{
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static PluginLoad Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct Welcome(int Protocol, HostLimits Limits, PluginLoad[] Plugins) : IWireMessage<Welcome>
{
    public static MessageKind Wire => MessageKind.Welcome;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static Welcome Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct PluginLoaded(ushort Index, bool Ok, string Error) : IWireMessage<PluginLoaded>
{
    public static MessageKind Wire => MessageKind.PluginLoaded;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static PluginLoaded Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct Registration(RegistrationKind Kind, string Name, string Text, string Usage, string Permission) : IWireBody<Registration>
{
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static Registration Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct Register(uint Correlation, ushort Plugin, Registration[] Items) : IWireMessage<Register>
{
    public static MessageKind Wire => MessageKind.Register;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static Register Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct RegistrationOutcome(bool Accepted, string Error, string Value) : IWireBody<RegistrationOutcome>
{
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static RegistrationOutcome Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct RegisterResult(uint Correlation, RegistrationOutcome[] Outcomes) : IWireMessage<RegisterResult>
{
    public static MessageKind Wire => MessageKind.RegisterResult;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static RegisterResult Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct PlayerSnapshot(int Id, string Name, string Look, string Motto, int Rank, int RoomId) : IWireBody<PlayerSnapshot>
{
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static PlayerSnapshot Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct Invoke(uint Correlation, ushort Plugin, InvokeKind Kind, byte[] Body) : IWireMessage<Invoke>
{
    public static MessageKind Wire => MessageKind.Invoke;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static Invoke Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct CommandInvocation(PlayerSnapshot Player, string Command, string[] Arguments) : IWireBody<CommandInvocation>
{
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static CommandInvocation Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct ValueChanged(string Key, string Value) : IWireBody<ValueChanged>
{
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static ValueChanged Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct InvokeResult(uint Correlation, bool Ok, string Error) : IWireMessage<InvokeResult>
{
    public static MessageKind Wire => MessageKind.InvokeResult;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static InvokeResult Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct Hook(uint Correlation, ushort Plugin, ushort Type, byte[] Body) : IWireMessage<Hook>
{
    public static MessageKind Wire => MessageKind.Hook;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static Hook Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct HookResult(uint Correlation, HookStatus Status, byte[] Body) : IWireMessage<HookResult>
{
    public static MessageKind Wire => MessageKind.HookResult;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static HookResult Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct Call(uint Correlation, ushort Plugin, CallKind Kind, byte Depth, byte[] Body) : IWireMessage<Call>
{
    public static MessageKind Wire => MessageKind.Call;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static Call Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct CallResult(uint Correlation, CallStatus Status, string Error, byte[] Body) : IWireMessage<CallResult>
{
    public static MessageKind Wire => MessageKind.CallResult;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static CallResult Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct Ping(uint Correlation) : IWireMessage<Ping>
{
    public static MessageKind Wire => MessageKind.Ping;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static Ping Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct Pong(uint Correlation) : IWireMessage<Pong>
{
    public static MessageKind Wire => MessageKind.Pong;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static Pong Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct Running(ushort Plugin, bool Active) : IWireMessage<Running>
{
    public static MessageKind Wire => MessageKind.Running;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static Running Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct LogLine(ushort Plugin, PluginLogLevel Level, string Message) : IWireBody<LogLine>
{
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static LogLine Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct LogBatch(LogLine[] Lines) : IWireMessage<LogBatch>
{
    public static MessageKind Wire => MessageKind.Log;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static LogBatch Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct Fatal(int Plugin, string Text) : IWireMessage<Fatal>
{
    public static MessageKind Wire => MessageKind.Fatal;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static Fatal Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct Stuck(ushort Plugin, int Seconds, string What) : IWireMessage<Stuck>
{
    public static MessageKind Wire => MessageKind.Stuck;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static Stuck Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct Shutdown(bool Restarting) : IWireMessage<Shutdown>
{
    public static MessageKind Wire => MessageKind.Shutdown;
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static Shutdown Read(ref WireReader reader) => throw new NotImplementedException();
}

internal readonly record struct PlayerText(int PlayerId, string Text) : IWireBody<PlayerText>
{
    public void Write(WireWriter writer) => throw new NotImplementedException();
    public static PlayerText Read(ref WireReader reader) => throw new NotImplementedException();
}
