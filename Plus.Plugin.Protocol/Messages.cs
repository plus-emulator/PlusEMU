// Written by tools/plugin-protocol/messages.py. Change the table there, not this file.
namespace Plus.Plugin.Protocol;

internal readonly record struct Hello(int Protocol, string Runtime, int ProcessId) : IWireMessage<Hello>
{
    public static MessageKind Wire => MessageKind.Hello;

    public void Write(WireWriter writer)
    {
        writer.WriteInt32(Protocol);
        writer.WriteString(Runtime);
        writer.WriteInt32(ProcessId);
    }

    public static Hello Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadInt32());
}

internal readonly record struct HostLimits(int QueueStuckSeconds, int LogLinesPerMinute, int StartSeconds, bool Debug, int SaveMs, int LargestCallBytes) : IWireBody<HostLimits>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(QueueStuckSeconds);
        writer.WriteInt32(LogLinesPerMinute);
        writer.WriteInt32(StartSeconds);
        writer.WriteBool(Debug);
        writer.WriteInt32(SaveMs);
        writer.WriteInt32(LargestCallBytes);
    }

    public static HostLimits Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadBool(),
            reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct PluginLoad(ushort Index, string Id, string Version, string AssemblyPath, string DataDirectory) : IWireBody<PluginLoad>
{
    public void Write(WireWriter writer)
    {
        writer.WriteUInt16(Index);
        writer.WriteString(Id);
        writer.WriteString(Version);
        writer.WriteString(AssemblyPath);
        writer.WriteString(DataDirectory);
    }

    public static PluginLoad Read(ref WireReader reader) =>
        new(reader.ReadUInt16(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadString());
}

internal readonly record struct Welcome(int Protocol, HostLimits Limits, PluginLoad[] Plugins) : IWireMessage<Welcome>
{
    public static MessageKind Wire => MessageKind.Welcome;

    public void Write(WireWriter writer)
    {
        writer.WriteInt32(Protocol);
        Limits.Write(writer);
        WireCodec.WriteList(writer, Plugins);
    }

    public static Welcome Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            HostLimits.Read(ref reader),
            WireCodec.ReadList<PluginLoad>(ref reader, 18));
}

internal readonly record struct PluginLoaded(ushort Index, bool Ok, string Error) : IWireMessage<PluginLoaded>
{
    public static MessageKind Wire => MessageKind.PluginLoaded;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt16(Index);
        writer.WriteBool(Ok);
        writer.WriteString(Error);
    }

    public static PluginLoaded Read(ref WireReader reader) =>
        new(reader.ReadUInt16(),
            reader.ReadBool(),
            reader.ReadString());
}

internal readonly record struct Registration(RegistrationKind Kind, string Name, string Text, string Usage, string Permission) : IWireBody<Registration>
{
    public void Write(WireWriter writer)
    {
        writer.WriteByte((byte)Kind);
        writer.WriteString(Name);
        writer.WriteString(Text);
        writer.WriteString(Usage);
        writer.WriteString(Permission);
    }

    public static Registration Read(ref WireReader reader) =>
        new(WireCodec.Known((RegistrationKind)reader.ReadByte()),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadString());
}

internal readonly record struct Register(uint Correlation, ushort Plugin, Registration[] Items) : IWireMessage<Register>
{
    public static MessageKind Wire => MessageKind.Register;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt32(Correlation);
        writer.WriteUInt16(Plugin);
        WireCodec.WriteList(writer, Items);
    }

    public static Register Read(ref WireReader reader) =>
        new(reader.ReadUInt32(),
            reader.ReadUInt16(),
            WireCodec.ReadList<Registration>(ref reader, 17));
}

internal readonly record struct RegistrationOutcome(bool Accepted, string Error, string Value) : IWireBody<RegistrationOutcome>
{
    public void Write(WireWriter writer)
    {
        writer.WriteBool(Accepted);
        writer.WriteString(Error);
        writer.WriteString(Value);
    }

    public static RegistrationOutcome Read(ref WireReader reader) =>
        new(reader.ReadBool(),
            reader.ReadString(),
            reader.ReadString());
}

internal readonly record struct RegisterResult(uint Correlation, RegistrationOutcome[] Outcomes) : IWireMessage<RegisterResult>
{
    public static MessageKind Wire => MessageKind.RegisterResult;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt32(Correlation);
        WireCodec.WriteList(writer, Outcomes);
    }

    public static RegisterResult Read(ref WireReader reader) =>
        new(reader.ReadUInt32(),
            WireCodec.ReadList<RegistrationOutcome>(ref reader, 9));
}

internal readonly record struct PlayerSnapshot(int Id, string Name, string Look, string Gender, string Motto, int RoomId) : IWireBody<PlayerSnapshot>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(Id);
        writer.WriteString(Name);
        writer.WriteString(Look);
        writer.WriteString(Gender);
        writer.WriteString(Motto);
        writer.WriteInt32(RoomId);
    }

    public static PlayerSnapshot Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadInt32());
}

internal readonly record struct Invoke(uint Correlation, ushort Plugin, InvokeKind Kind, byte[] Body) : IWireMessage<Invoke>
{
    public static MessageKind Wire => MessageKind.Invoke;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt32(Correlation);
        writer.WriteUInt16(Plugin);
        writer.WriteByte((byte)Kind);
        writer.WriteBytes(Body);
    }

    public static Invoke Read(ref WireReader reader) =>
        new(reader.ReadUInt32(),
            reader.ReadUInt16(),
            WireCodec.Known((InvokeKind)reader.ReadByte()),
            reader.ReadBytes().ToArray());
}

internal readonly record struct CommandInvocation(PlayerSnapshot Player, string Command, string[] Arguments) : IWireBody<CommandInvocation>
{
    public void Write(WireWriter writer)
    {
        Player.Write(writer);
        writer.WriteString(Command);
        writer.WriteStrings(Arguments);
    }

    public static CommandInvocation Read(ref WireReader reader) =>
        new(PlayerSnapshot.Read(ref reader),
            reader.ReadString(),
            reader.ReadStrings());
}

internal readonly record struct RconInvocation(string Command, string[] Arguments) : IWireBody<RconInvocation>
{
    public void Write(WireWriter writer)
    {
        writer.WriteString(Command);
        writer.WriteStrings(Arguments);
    }

    public static RconInvocation Read(ref WireReader reader) =>
        new(reader.ReadString(),
            reader.ReadStrings());
}

internal readonly record struct ValueChanged(string Key, string Value) : IWireBody<ValueChanged>
{
    public void Write(WireWriter writer)
    {
        writer.WriteString(Key);
        writer.WriteString(Value);
    }

    public static ValueChanged Read(ref WireReader reader) =>
        new(reader.ReadString(),
            reader.ReadString());
}

internal readonly record struct InvokeResult(uint Correlation, bool Ok, string Error) : IWireMessage<InvokeResult>
{
    public static MessageKind Wire => MessageKind.InvokeResult;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt32(Correlation);
        writer.WriteBool(Ok);
        writer.WriteString(Error);
    }

    public static InvokeResult Read(ref WireReader reader) =>
        new(reader.ReadUInt32(),
            reader.ReadBool(),
            reader.ReadString());
}

internal readonly record struct Hook(uint Correlation, ushort Plugin, ushort Type, ushort Handler, byte[] Body) : IWireMessage<Hook>
{
    public static MessageKind Wire => MessageKind.Hook;

    /// <summary>How many messages with rights or rows of players the plugin process must have taken in before it answers.</summary>
    public ulong After { get; init; }

    public void Write(WireWriter writer)
    {
        writer.WriteUInt32(Correlation);
        writer.WriteUInt16(Plugin);
        writer.WriteUInt16(Type);
        writer.WriteUInt16(Handler);
        writer.WriteBytes(Body);
        writer.WriteUInt64(After);
    }

    public static Hook Read(ref WireReader reader) =>
        new(reader.ReadUInt32(),
            reader.ReadUInt16(),
            reader.ReadUInt16(),
            reader.ReadUInt16(),
            reader.ReadBytes().ToArray())
        {
            After = reader.ReadUInt64(),
        };
}

internal readonly record struct HookResult(uint Correlation, HookStatus Status, byte[] Body) : IWireMessage<HookResult>
{
    public static MessageKind Wire => MessageKind.HookResult;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt32(Correlation);
        writer.WriteByte((byte)Status);
        writer.WriteBytes(Body);
    }

    public static HookResult Read(ref WireReader reader) =>
        new(reader.ReadUInt32(),
            WireCodec.Known((HookStatus)reader.ReadByte()),
            reader.ReadBytes().ToArray());
}

internal readonly record struct Call(uint Correlation, ushort Plugin, CallKind Kind, byte Depth, byte[] Body) : IWireMessage<Call>
{
    public static MessageKind Wire => MessageKind.Call;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt32(Correlation);
        writer.WriteUInt16(Plugin);
        writer.WriteUInt16((ushort)Kind);
        writer.WriteByte(Depth);
        writer.WriteBytes(Body);
    }

    public static Call Read(ref WireReader reader) =>
        new(reader.ReadUInt32(),
            reader.ReadUInt16(),
            WireCodec.Known((CallKind)reader.ReadUInt16()),
            reader.ReadByte(),
            reader.ReadBytes().ToArray());
}

internal readonly record struct CallResult(uint Correlation, CallStatus Status, string Error, byte[] Body) : IWireMessage<CallResult>
{
    public static MessageKind Wire => MessageKind.CallResult;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt32(Correlation);
        writer.WriteByte((byte)Status);
        writer.WriteString(Error);
        writer.WriteBytes(Body);
    }

    public static CallResult Read(ref WireReader reader) =>
        new(reader.ReadUInt32(),
            WireCodec.Known((CallStatus)reader.ReadByte()),
            reader.ReadString(),
            reader.ReadBytes().ToArray());
}

internal readonly record struct Ping(uint Correlation) : IWireMessage<Ping>
{
    public static MessageKind Wire => MessageKind.Ping;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt32(Correlation);
    }

    public static Ping Read(ref WireReader reader) => new(reader.ReadUInt32());
}

/// <param name="Token">The bytes that the plugin process wrote first on each of its lines.</param>
internal readonly record struct HookLinesReady(byte[] Token) : IWireMessage<HookLinesReady>
{
    public static MessageKind Wire => MessageKind.HookLinesReady;

    public void Write(WireWriter writer)
    {
        writer.WriteBytes(Token);
    }

    public static HookLinesReady Read(ref WireReader reader) => new(reader.ReadBytes().ToArray());
}

internal readonly record struct Pong(uint Correlation) : IWireMessage<Pong>
{
    public static MessageKind Wire => MessageKind.Pong;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt32(Correlation);
    }

    public static Pong Read(ref WireReader reader) => new(reader.ReadUInt32());
}

internal readonly record struct Running(ushort Plugin, bool Active) : IWireMessage<Running>
{
    public static MessageKind Wire => MessageKind.Running;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt16(Plugin);
        writer.WriteBool(Active);
    }

    public static Running Read(ref WireReader reader) =>
        new(reader.ReadUInt16(),
            reader.ReadBool());
}

internal readonly record struct LogLine(ushort Plugin, PluginLogLevel Level, string Message) : IWireBody<LogLine>
{
    public void Write(WireWriter writer)
    {
        writer.WriteUInt16(Plugin);
        writer.WriteByte((byte)Level);
        writer.WriteString(Message);
    }

    public static LogLine Read(ref WireReader reader) =>
        new(reader.ReadUInt16(),
            WireCodec.Known((PluginLogLevel)reader.ReadByte()),
            reader.ReadString());
}

internal readonly record struct LogBatch(LogLine[] Lines) : IWireMessage<LogBatch>
{
    public static MessageKind Wire => MessageKind.Log;

    public void Write(WireWriter writer)
    {
        WireCodec.WriteList(writer, Lines);
    }

    public static LogBatch Read(ref WireReader reader) => new(WireCodec.ReadList<LogLine>(ref reader, 7));
}

internal readonly record struct Fatal(int Plugin, string Text) : IWireMessage<Fatal>
{
    public static MessageKind Wire => MessageKind.Fatal;

    public void Write(WireWriter writer)
    {
        writer.WriteInt32(Plugin);
        writer.WriteString(Text);
    }

    public static Fatal Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString());
}

internal readonly record struct Stuck(ushort Plugin, int Seconds, string What) : IWireMessage<Stuck>
{
    public static MessageKind Wire => MessageKind.Stuck;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt16(Plugin);
        writer.WriteInt32(Seconds);
        writer.WriteString(What);
    }

    public static Stuck Read(ref WireReader reader) =>
        new(reader.ReadUInt16(),
            reader.ReadInt32(),
            reader.ReadString());
}

internal readonly record struct HandlerFailed(ushort Plugin, string What, string Error) : IWireMessage<HandlerFailed>
{
    public static MessageKind Wire => MessageKind.HandlerFailed;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt16(Plugin);
        writer.WriteString(What);
        writer.WriteString(Error);
    }

    public static HandlerFailed Read(ref WireReader reader) =>
        new(reader.ReadUInt16(),
            reader.ReadString(),
            reader.ReadString());
}

internal readonly record struct Shutdown(bool Restarting) : IWireMessage<Shutdown>
{
    public static MessageKind Wire => MessageKind.Shutdown;

    public void Write(WireWriter writer)
    {
        writer.WriteBool(Restarting);
    }

    public static Shutdown Read(ref WireReader reader) => new(reader.ReadBool());
}

internal readonly record struct PlayerText(int PlayerId, string Text) : IWireBody<PlayerText>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteString(Text);
    }

    public static PlayerText Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString());
}

internal readonly record struct Event(ushort Type, ushort Plugin, ulong Sequence, ulong Version, byte[] Body) : IWireMessage<Event>
{
    public static MessageKind Wire => MessageKind.Event;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt16(Type);
        writer.WriteUInt16(Plugin);
        writer.WriteUInt64(Sequence);
        writer.WriteUInt64(Version);
        writer.WriteBytes(Body);
    }

    public static Event Read(ref WireReader reader) =>
        new(reader.ReadUInt16(),
            reader.ReadUInt16(),
            reader.ReadUInt64(),
            reader.ReadUInt64(),
            reader.ReadBytes().ToArray());
}

internal readonly record struct PlayersOnline(ushort Plugin, ulong Version, PlayerSnapshot[] Players, int[] Idle) : IWireMessage<PlayersOnline>
{
    public static MessageKind Wire => MessageKind.PlayersOnline;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt16(Plugin);
        writer.WriteUInt64(Version);
        WireCodec.WriteList(writer, Players);
        writer.WriteInt32s(Idle);
    }

    public static PlayersOnline Read(ref WireReader reader) =>
        new(reader.ReadUInt16(),
            reader.ReadUInt64(),
            WireCodec.ReadList<PlayerSnapshot>(ref reader, 24),
            reader.ReadInt32s());
}

internal readonly record struct PlayersGone(ushort Plugin, PlayerSnapshot[] Players) : IWireMessage<PlayersGone>
{
    public static MessageKind Wire => MessageKind.PlayersGone;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt16(Plugin);
        WireCodec.WriteList(writer, Players);
    }

    public static PlayersGone Read(ref WireReader reader) =>
        new(reader.ReadUInt16(),
            WireCodec.ReadList<PlayerSnapshot>(ref reader, 24));
}

internal readonly record struct PlayerRoomEntry(int PlayerId, int RoomId, string RoomName, int OwnerId, string OwnerName) : IWireBody<PlayerRoomEntry>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(RoomId);
        writer.WriteString(RoomName);
        writer.WriteInt32(OwnerId);
        writer.WriteString(OwnerName);
    }

    public static PlayerRoomEntry Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadInt32(),
            reader.ReadString());
}

internal readonly record struct PlayerRoomExit(int PlayerId, int RoomId) : IWireBody<PlayerRoomExit>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(RoomId);
    }

    public static PlayerRoomExit Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct ChatLine(int PlayerId, int RoomId, string Text, byte Kind, int TargetId, int[] HeardBy) : IWireBody<ChatLine>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(RoomId);
        writer.WriteString(Text);
        writer.WriteByte(Kind);
        writer.WriteInt32(TargetId);
        writer.WriteInt32s(HeardBy);
    }

    public static ChatLine Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadByte(),
            reader.ReadInt32(),
            reader.ReadInt32s());
}

internal readonly record struct ChatAnswer(bool Cancelled, string Reason, string Text) : IWireBody<ChatAnswer>
{
    public void Write(WireWriter writer)
    {
        writer.WriteBool(Cancelled);
        writer.WriteString(Reason);
        writer.WriteString(Text);
    }

    public static ChatAnswer Read(ref WireReader reader) =>
        new(reader.ReadBool(),
            reader.ReadString(),
            reader.ReadString());
}

internal readonly record struct WalkRequest(int PlayerId, int RoomId, int FromX, int FromY, int ToX, int ToY, long SinceLastMicroseconds) : IWireBody<WalkRequest>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(RoomId);
        writer.WriteInt32(FromX);
        writer.WriteInt32(FromY);
        writer.WriteInt32(ToX);
        writer.WriteInt32(ToY);
        writer.WriteInt64(SinceLastMicroseconds);
    }

    public static WalkRequest Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt64());
}

internal readonly record struct CancelAnswer(bool Cancelled, string Reason) : IWireBody<CancelAnswer>
{
    public void Write(WireWriter writer)
    {
        writer.WriteBool(Cancelled);
        writer.WriteString(Reason);
    }

    public static CancelAnswer Read(ref WireReader reader) =>
        new(reader.ReadBool(),
            reader.ReadString());
}

internal readonly record struct StepLine(int PlayerId, int RoomId, int Avatar, int FromX, int FromY, int ToX, int ToY) : IWireBody<StepLine>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(RoomId);
        writer.WriteInt32(Avatar);
        writer.WriteInt32(FromX);
        writer.WriteInt32(FromY);
        writer.WriteInt32(ToX);
        writer.WriteInt32(ToY);
    }

    public static StepLine Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct FurniSnapshot(int Id, int DefinitionId, string ItemName, string InteractionName, int X, int Y, int Width, int Length, double Height, int Rotation, string State, int OwnerId) : IWireBody<FurniSnapshot>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(Id);
        writer.WriteInt32(DefinitionId);
        writer.WriteString(ItemName);
        writer.WriteString(InteractionName);
        writer.WriteInt32(X);
        writer.WriteInt32(Y);
        writer.WriteInt32(Width);
        writer.WriteInt32(Length);
        writer.WriteDouble(Height);
        writer.WriteInt32(Rotation);
        writer.WriteString(State);
        writer.WriteInt32(OwnerId);
    }

    public static FurniSnapshot Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadDouble(),
            reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadInt32());
}

internal readonly record struct FurniChange(int PlayerId, int RoomId, FurniSnapshot Furni, int FromX, int FromY, int OldRotation) : IWireBody<FurniChange>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(RoomId);
        Furni.Write(writer);
        writer.WriteInt32(FromX);
        writer.WriteInt32(FromY);
        writer.WriteInt32(OldRotation);
    }

    public static FurniChange Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            FurniSnapshot.Read(ref reader),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct FurniMove(int PlayerId, int RoomId, FurniSnapshot Furni, int X, int Y, int Rotation) : IWireBody<FurniMove>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(RoomId);
        Furni.Write(writer);
        writer.WriteInt32(X);
        writer.WriteInt32(Y);
        writer.WriteInt32(Rotation);
    }

    public static FurniMove Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            FurniSnapshot.Read(ref reader),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct FurniDefinitionSnapshot(int Id, string ItemName, string PublicName, byte Kind, int ClientId, string InteractionName, int Width, int Length, double Height, bool CanStack, bool CanWalk, bool CanSit) : IWireBody<FurniDefinitionSnapshot>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(Id);
        writer.WriteString(ItemName);
        writer.WriteString(PublicName);
        writer.WriteByte(Kind);
        writer.WriteInt32(ClientId);
        writer.WriteString(InteractionName);
        writer.WriteInt32(Width);
        writer.WriteInt32(Length);
        writer.WriteDouble(Height);
        writer.WriteBool(CanStack);
        writer.WriteBool(CanWalk);
        writer.WriteBool(CanSit);
    }

    public static FurniDefinitionSnapshot Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadByte(),
            reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadDouble(),
            reader.ReadBool(),
            reader.ReadBool(),
            reader.ReadBool());
}

internal readonly record struct FurniPlacement(int PlayerId, int RoomId, FurniDefinitionSnapshot Furni, int X, int Y, int Rotation) : IWireBody<FurniPlacement>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(RoomId);
        Furni.Write(writer);
        writer.WriteInt32(X);
        writer.WriteInt32(Y);
        writer.WriteInt32(Rotation);
    }

    public static FurniPlacement Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            FurniDefinitionSnapshot.Read(ref reader),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct PurchaseLine(int PlayerId, int PageId, int OfferId, string OfferName, int Amount, int Credits, int Points, int PointsType) : IWireBody<PurchaseLine>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(PageId);
        writer.WriteInt32(OfferId);
        writer.WriteString(OfferName);
        writer.WriteInt32(Amount);
        writer.WriteInt32(Credits);
        writer.WriteInt32(Points);
        writer.WriteInt32(PointsType);
    }

    public static PurchaseLine Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct PurchaseRequest(int PlayerId, int PageId, int OfferId, string OfferName, int Amount) : IWireBody<PurchaseRequest>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(PageId);
        writer.WriteInt32(OfferId);
        writer.WriteString(OfferName);
        writer.WriteInt32(Amount);
    }

    public static PurchaseRequest Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadInt32());
}

internal readonly record struct TradeLine(int FirstId, int SecondId, int RoomId) : IWireBody<TradeLine>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(FirstId);
        writer.WriteInt32(SecondId);
        writer.WriteInt32(RoomId);
    }

    public static TradeLine Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct AchievementLine(int PlayerId, string Achievement, int Level) : IWireBody<AchievementLine>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteString(Achievement);
        writer.WriteInt32(Level);
    }

    public static AchievementLine Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadInt32());
}

internal readonly record struct ScoreLine(int RoomId, byte Team, int Score, int PlayerId) : IWireBody<ScoreLine>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(RoomId);
        writer.WriteByte(Team);
        writer.WriteInt32(Score);
        writer.WriteInt32(PlayerId);
    }

    public static ScoreLine Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadByte(),
            reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct RoomLoad(int RoomId, string RoomName, int OwnerId, string OwnerName) : IWireBody<RoomLoad>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(RoomId);
        writer.WriteString(RoomName);
        writer.WriteInt32(OwnerId);
        writer.WriteString(OwnerName);
    }

    public static RoomLoad Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadInt32(),
            reader.ReadString());
}

internal readonly record struct PlayerIdle(int PlayerId, bool Idle) : IWireBody<PlayerIdle>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteBool(Idle);
    }

    public static PlayerIdle Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadBool());
}

internal readonly record struct PlayerChange(int PlayerId, string Name, string Look, string Gender, string Motto) : IWireBody<PlayerChange>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteString(Name);
        writer.WriteString(Look);
        writer.WriteString(Gender);
        writer.WriteString(Motto);
    }

    public static PlayerChange Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadString());
}

internal readonly record struct Column(string Name, ColumnType Type, int Length, byte KeyOrder, bool Index) : IWireBody<Column>
{
    public void Write(WireWriter writer)
    {
        writer.WriteString(Name);
        writer.WriteByte((byte)Type);
        writer.WriteInt32(Length);
        writer.WriteByte(KeyOrder);
        writer.WriteBool(Index);
    }

    public static Column Read(ref WireReader reader) =>
        new(reader.ReadString(),
            WireCodec.Known((ColumnType)reader.ReadByte()),
            reader.ReadInt32(),
            reader.ReadByte(),
            reader.ReadBool());
}

internal readonly record struct TableSchema(string Name, bool PlayerData, Column[] Columns) : IWireBody<TableSchema>
{
    public void Write(WireWriter writer)
    {
        writer.WriteString(Name);
        writer.WriteBool(PlayerData);
        WireCodec.WriteList(writer, Columns);
    }

    public static TableSchema Read(ref WireReader reader) =>
        new(reader.ReadString(),
            reader.ReadBool(),
            WireCodec.ReadList<Column>(ref reader, 11));
}

internal readonly record struct TableList(TableSchema[] Tables) : IWireBody<TableList>
{
    public void Write(WireWriter writer)
    {
        WireCodec.WriteList(writer, Tables);
    }

    public static TableList Read(ref WireReader reader) => new(WireCodec.ReadList<TableSchema>(ref reader, 9));
}

internal readonly record struct Cell(long Number, string Text) : IWireBody<Cell>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt64(Number);
        writer.WriteString(Text);
    }

    public static Cell Read(ref WireReader reader) =>
        new(reader.ReadInt64(),
            reader.ReadString());
}

internal readonly record struct Row(Cell[] Cells) : IWireBody<Row>
{
    public void Write(WireWriter writer)
    {
        WireCodec.WriteList(writer, Cells);
    }

    public static Row Read(ref WireReader reader) => new(WireCodec.ReadList<Cell>(ref reader, 12));
}

internal readonly record struct TableQuery(uint Transaction, string Table, TableOp Op, string Column, Cell[] Arguments, int Limit, bool Descending, Row[] Rows) : IWireBody<TableQuery>
{
    public void Write(WireWriter writer)
    {
        writer.WriteUInt32(Transaction);
        writer.WriteString(Table);
        writer.WriteByte((byte)Op);
        writer.WriteString(Column);
        WireCodec.WriteList(writer, Arguments);
        writer.WriteInt32(Limit);
        writer.WriteBool(Descending);
        WireCodec.WriteList(writer, Rows);
    }

    public static TableQuery Read(ref WireReader reader) =>
        new(reader.ReadUInt32(),
            reader.ReadString(),
            WireCodec.Known((TableOp)reader.ReadByte()),
            reader.ReadString(),
            WireCodec.ReadList<Cell>(ref reader, 12),
            reader.ReadInt32(),
            reader.ReadBool(),
            WireCodec.ReadList<Row>(ref reader, 4));
}

internal readonly record struct TableResult(long Number, Row[] Rows) : IWireBody<TableResult>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt64(Number);
        WireCodec.WriteList(writer, Rows);
    }

    public static TableResult Read(ref WireReader reader) =>
        new(reader.ReadInt64(),
            WireCodec.ReadList<Row>(ref reader, 4));
}

internal readonly record struct TransactionRef(uint Transaction) : IWireBody<TransactionRef>
{
    public void Write(WireWriter writer)
    {
        writer.WriteUInt32(Transaction);
    }

    public static TransactionRef Read(ref WireReader reader) => new(reader.ReadUInt32());
}

internal readonly record struct PlayerDataRow(ushort Table, int PlayerId, bool Exists, Cell[] Cells) : IWireBody<PlayerDataRow>
{
    public void Write(WireWriter writer)
    {
        writer.WriteUInt16(Table);
        writer.WriteInt32(PlayerId);
        writer.WriteBool(Exists);
        WireCodec.WriteList(writer, Cells);
    }

    public static PlayerDataRow Read(ref WireReader reader) =>
        new(reader.ReadUInt16(),
            reader.ReadInt32(),
            reader.ReadBool(),
            WireCodec.ReadList<Cell>(ref reader, 12));
}

internal readonly record struct PlayerData(ushort Plugin, ulong Sequence, PlayerDataRow[] Rows) : IWireMessage<PlayerData>
{
    public static MessageKind Wire => MessageKind.PlayerData;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt16(Plugin);
        writer.WriteUInt64(Sequence);
        WireCodec.WriteList(writer, Rows);
    }

    public static PlayerData Read(ref WireReader reader) =>
        new(reader.ReadUInt16(),
            reader.ReadUInt64(),
            WireCodec.ReadList<PlayerDataRow>(ref reader, 11));
}

internal readonly record struct PlayerDataSave(uint Save, bool Last, ulong LastEvent, PlayerDataRow[] Rows) : IWireBody<PlayerDataSave>
{
    public void Write(WireWriter writer)
    {
        writer.WriteUInt32(Save);
        writer.WriteBool(Last);
        writer.WriteUInt64(LastEvent);
        WireCodec.WriteList(writer, Rows);
    }

    public static PlayerDataSave Read(ref WireReader reader) =>
        new(reader.ReadUInt32(),
            reader.ReadBool(),
            reader.ReadUInt64(),
            WireCodec.ReadList<PlayerDataRow>(ref reader, 11));
}

internal readonly record struct RefusedRow(ushort Table, int PlayerId, string Reason) : IWireBody<RefusedRow>
{
    public void Write(WireWriter writer)
    {
        writer.WriteUInt16(Table);
        writer.WriteInt32(PlayerId);
        writer.WriteString(Reason);
    }

    public static RefusedRow Read(ref WireReader reader) =>
        new(reader.ReadUInt16(),
            reader.ReadInt32(),
            reader.ReadString());
}

internal readonly record struct SaveResult(RefusedRow[] Refused) : IWireBody<SaveResult>
{
    public void Write(WireWriter writer)
    {
        WireCodec.WriteList(writer, Refused);
    }

    public static SaveResult Read(ref WireReader reader) => new(WireCodec.ReadList<RefusedRow>(ref reader, 10));
}

internal readonly record struct CurrencyChange(int PlayerId, int Type, int Amount, string OnceKey, bool KeepForever) : IWireBody<CurrencyChange>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(Type);
        writer.WriteInt32(Amount);
        writer.WriteString(OnceKey);
        writer.WriteBool(KeepForever);
    }

    public static CurrencyChange Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadBool());
}

internal readonly record struct BadgeChange(int PlayerId, string Badge, bool Take, string OnceKey, bool KeepForever) : IWireBody<BadgeChange>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteString(Badge);
        writer.WriteBool(Take);
        writer.WriteString(OnceKey);
        writer.WriteBool(KeepForever);
    }

    public static BadgeChange Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadBool(),
            reader.ReadString(),
            reader.ReadBool());
}

internal readonly record struct FurniGift(int PlayerId, int DefinitionId, int Amount, string OnceKey, bool KeepForever) : IWireBody<FurniGift>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(DefinitionId);
        writer.WriteInt32(Amount);
        writer.WriteString(OnceKey);
        writer.WriteBool(KeepForever);
    }

    public static FurniGift Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadBool());
}

internal readonly record struct LookChange(int PlayerId, string Look, string Gender) : IWireBody<LookChange>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteString(Look);
        writer.WriteString(Gender);
    }

    public static LookChange Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadString());
}

internal readonly record struct EffectGift(int PlayerId, int EffectId, long Seconds) : IWireBody<EffectGift>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(EffectId);
        writer.WriteInt64(Seconds);
    }

    public static EffectGift Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt64());
}

internal readonly record struct EffectShow(int PlayerId, int EffectId) : IWireBody<EffectShow>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(EffectId);
    }

    public static EffectShow Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct Sanction(int PlayerId, long Seconds, string Reason) : IWireBody<Sanction>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt64(Seconds);
        writer.WriteString(Reason);
    }

    public static Sanction Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt64(),
            reader.ReadString());
}

internal readonly record struct BubbleText(int PlayerId, string Text, string Image) : IWireBody<BubbleText>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteString(Text);
        writer.WriteString(Image);
    }

    public static BubbleText Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadString());
}

internal readonly record struct FurniCountQuery(int PlayerId, int DefinitionId) : IWireBody<FurniCountQuery>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(DefinitionId);
    }

    public static FurniCountQuery Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct FurniCount(int Count) : IWireBody<FurniCount>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(Count);
    }

    public static FurniCount Read(ref WireReader reader) => new(reader.ReadInt32());
}

internal readonly record struct FurniDelete(int PlayerId, int[] FurniIds) : IWireBody<FurniDelete>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32s(FurniIds);
    }

    public static FurniDelete Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32s());
}

internal readonly record struct CommandsQuery(int PlayerId) : IWireBody<CommandsQuery>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
    }

    public static CommandsQuery Read(ref WireReader reader) => new(reader.ReadInt32());
}

internal readonly record struct CommandRow(string Name, string Usage, string Description) : IWireBody<CommandRow>
{
    public void Write(WireWriter writer)
    {
        writer.WriteString(Name);
        writer.WriteString(Usage);
        writer.WriteString(Description);
    }

    public static CommandRow Read(ref WireReader reader) =>
        new(reader.ReadString(),
            reader.ReadString(),
            reader.ReadString());
}

internal readonly record struct CommandList(CommandRow[] Commands) : IWireBody<CommandList>
{
    public void Write(WireWriter writer)
    {
        WireCodec.WriteList(writer, Commands);
    }

    public static CommandList Read(ref WireReader reader) => new(WireCodec.ReadList<CommandRow>(ref reader, 12));
}

internal readonly record struct FriendQuery(int PlayerId, int OtherId) : IWireBody<FriendQuery>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(OtherId);
    }

    public static FriendQuery Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct FriendAnswer(bool IsFriend) : IWireBody<FriendAnswer>
{
    public void Write(WireWriter writer)
    {
        writer.WriteBool(IsFriend);
    }

    public static FriendAnswer Read(ref WireReader reader) => new(reader.ReadBool());
}

internal readonly record struct FriendCategoryRow(int Id, string Name) : IWireBody<FriendCategoryRow>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(Id);
        writer.WriteString(Name);
    }

    public static FriendCategoryRow Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString());
}

internal readonly record struct FriendPlacement(int FriendId, int CategoryId) : IWireBody<FriendPlacement>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(FriendId);
        writer.WriteInt32(CategoryId);
    }

    public static FriendPlacement Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct FriendCategoryList(int PlayerId, FriendCategoryRow[] Categories, FriendPlacement[] Friends) : IWireBody<FriendCategoryList>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        WireCodec.WriteList(writer, Categories);
        WireCodec.WriteList(writer, Friends);
    }

    public static FriendCategoryList Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            WireCodec.ReadList<FriendCategoryRow>(ref reader, 8),
            WireCodec.ReadList<FriendPlacement>(ref reader, 8));
}

internal readonly record struct ProfileQuery(int[] Ids, string Name) : IWireBody<ProfileQuery>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32s(Ids);
        writer.WriteString(Name);
    }

    public static ProfileQuery Read(ref WireReader reader) =>
        new(reader.ReadInt32s(),
            reader.ReadString());
}

internal readonly record struct PlayerProfileRow(PlayerSnapshot Player, bool Online) : IWireBody<PlayerProfileRow>
{
    public void Write(WireWriter writer)
    {
        Player.Write(writer);
        writer.WriteBool(Online);
    }

    public static PlayerProfileRow Read(ref WireReader reader) =>
        new(PlayerSnapshot.Read(ref reader),
            reader.ReadBool());
}

internal readonly record struct ProfileList(PlayerProfileRow[] Players) : IWireBody<ProfileList>
{
    public void Write(WireWriter writer)
    {
        WireCodec.WriteList(writer, Players);
    }

    public static ProfileList Read(ref WireReader reader) => new(WireCodec.ReadList<PlayerProfileRow>(ref reader, 25));
}

internal readonly record struct RightNumber(string Key, int Value) : IWireBody<RightNumber>
{
    public void Write(WireWriter writer)
    {
        writer.WriteString(Key);
        writer.WriteInt32(Value);
    }

    public static RightNumber Read(ref WireReader reader) =>
        new(reader.ReadString(),
            reader.ReadInt32());
}

internal readonly record struct PlayerRightsRow(int PlayerId, string[] Keys, RightNumber[] Numbers) : IWireBody<PlayerRightsRow>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteStrings(Keys);
        WireCodec.WriteList(writer, Numbers);
    }

    public static PlayerRightsRow Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadStrings(),
            WireCodec.ReadList<RightNumber>(ref reader, 8));
}

internal readonly record struct PlayerRights(ushort Plugin, PlayerRightsRow[] Players) : IWireMessage<PlayerRights>
{
    public static MessageKind Wire => MessageKind.PlayerRights;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt16(Plugin);
        WireCodec.WriteList(writer, Players);
    }

    public static PlayerRights Read(ref WireReader reader) =>
        new(reader.ReadUInt16(),
            WireCodec.ReadList<PlayerRightsRow>(ref reader, 12));
}

internal readonly record struct ClientMessageIn(int PlayerId, string Name, int Request, byte[] Body) : IWireBody<ClientMessageIn>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteString(Name);
        writer.WriteInt32(Request);
        writer.WriteBytes(Body);
    }

    public static ClientMessageIn Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadInt32(),
            reader.ReadBytes().ToArray());
}

internal readonly record struct ClientReadyLine(int PlayerId, string Version) : IWireBody<ClientReadyLine>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteString(Version);
    }

    public static ClientReadyLine Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString());
}

internal readonly record struct ClientMessageOut(int PlayerId, string Name, int Request, bool TooLarge, byte[] Body) : IWireBody<ClientMessageOut>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteString(Name);
        writer.WriteInt32(Request);
        writer.WriteBool(TooLarge);
        writer.WriteBytes(Body);
    }

    public static ClientMessageOut Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadInt32(),
            reader.ReadBool(),
            reader.ReadBytes().ToArray());
}

internal readonly record struct ClientDropped(ushort Plugin) : IWireMessage<ClientDropped>
{
    public static MessageKind Wire => MessageKind.ClientDropped;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt16(Plugin);
    }

    public static ClientDropped Read(ref WireReader reader) => new(reader.ReadUInt16());
}

internal readonly record struct Handled(ushort Plugin, ulong Events, ulong Invokes) : IWireMessage<Handled>
{
    public static MessageKind Wire => MessageKind.Handled;

    public void Write(WireWriter writer)
    {
        writer.WriteUInt16(Plugin);
        writer.WriteUInt64(Events);
        writer.WriteUInt64(Invokes);
    }

    public static Handled Read(ref WireReader reader) =>
        new(reader.ReadUInt16(),
            reader.ReadUInt64(),
            reader.ReadUInt64());
}

internal readonly record struct WiredFieldSpec(WiredFieldKind Kind, string Label, int Slot, int Min, int Max, int Default, string[] Options) : IWireBody<WiredFieldSpec>
{
    public void Write(WireWriter writer)
    {
        writer.WriteByte((byte)Kind);
        writer.WriteString(Label);
        writer.WriteInt32(Slot);
        writer.WriteInt32(Min);
        writer.WriteInt32(Max);
        writer.WriteInt32(Default);
        writer.WriteStrings(Options);
    }

    public static WiredFieldSpec Read(ref WireReader reader) =>
        new(WireCodec.Known((WiredFieldKind)reader.ReadByte()),
            reader.ReadString(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadStrings());
}

internal readonly record struct WiredBoxSpec(string Name, WiredBoxKind Kind, ushort Handler, int Needs, bool Else, int MatchSlot, WiredEditorWay Way, string Editor, WiredFieldSpec[] Fields) : IWireBody<WiredBoxSpec>
{
    public void Write(WireWriter writer)
    {
        writer.WriteString(Name);
        writer.WriteByte((byte)Kind);
        writer.WriteUInt16(Handler);
        writer.WriteInt32(Needs);
        writer.WriteBool(Else);
        writer.WriteInt32(MatchSlot);
        writer.WriteByte((byte)Way);
        writer.WriteString(Editor);
        WireCodec.WriteList(writer, Fields);
    }

    public static WiredBoxSpec Read(ref WireReader reader) =>
        new(reader.ReadString(),
            WireCodec.Known((WiredBoxKind)reader.ReadByte()),
            reader.ReadUInt16(),
            reader.ReadInt32(),
            reader.ReadBool(),
            reader.ReadInt32(),
            WireCodec.Known((WiredEditorWay)reader.ReadByte()),
            reader.ReadString(),
            WireCodec.ReadList<WiredFieldSpec>(ref reader, 25));
}

internal readonly record struct WiredBoxList(WiredBoxSpec[] Boxes) : IWireBody<WiredBoxList>
{
    public void Write(WireWriter writer)
    {
        WireCodec.WriteList(writer, Boxes);
    }

    public static WiredBoxList Read(ref WireReader reader) => new(WireCodec.ReadList<WiredBoxSpec>(ref reader, 25));
}

internal readonly record struct WiredBoxOutcomes(RegistrationOutcome[] Outcomes) : IWireBody<WiredBoxOutcomes>
{
    public void Write(WireWriter writer)
    {
        WireCodec.WriteList(writer, Outcomes);
    }

    public static WiredBoxOutcomes Read(ref WireReader reader) => new(WireCodec.ReadList<RegistrationOutcome>(ref reader, 9));
}

internal readonly record struct WiredAvatar(int Id, int PlayerId, string Name, int X, int Y, double Z, int Rotation, byte Team, int Effect, int HandItem, bool IsBot) : IWireBody<WiredAvatar>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(Id);
        writer.WriteInt32(PlayerId);
        writer.WriteString(Name);
        writer.WriteInt32(X);
        writer.WriteInt32(Y);
        writer.WriteDouble(Z);
        writer.WriteInt32(Rotation);
        writer.WriteByte(Team);
        writer.WriteInt32(Effect);
        writer.WriteInt32(HandItem);
        writer.WriteBool(IsBot);
    }

    public static WiredAvatar Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadDouble(),
            reader.ReadInt32(),
            reader.ReadByte(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadBool());
}

internal readonly record struct WiredTeam(byte Team, int Score, int[] Members) : IWireBody<WiredTeam>
{
    public void Write(WireWriter writer)
    {
        writer.WriteByte(Team);
        writer.WriteInt32(Score);
        writer.WriteInt32s(Members);
    }

    public static WiredTeam Read(ref WireReader reader) =>
        new(reader.ReadByte(),
            reader.ReadInt32(),
            reader.ReadInt32s());
}

internal readonly record struct WiredHookRequest(int RoomId, int[] Numbers, string Text, int[] FurniIds, int DelayMs, string EventKind, string EventText, byte EventTeam, long EventValue, string PluginTrigger, int Key, WiredAvatar[] Actors, FurniSnapshot[] EventFurni, int[] SelectedAvatars, int[] SelectedFurni, FurniSnapshot[] Picked, WiredAvatar[] Avatars, bool GameRunning, WiredTeam[] Teams) : IWireBody<WiredHookRequest>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(RoomId);
        writer.WriteInt32s(Numbers);
        writer.WriteString(Text);
        writer.WriteInt32s(FurniIds);
        writer.WriteInt32(DelayMs);
        writer.WriteString(EventKind);
        writer.WriteString(EventText);
        writer.WriteByte(EventTeam);
        writer.WriteInt64(EventValue);
        writer.WriteString(PluginTrigger);
        writer.WriteInt32(Key);
        WireCodec.WriteList(writer, Actors);
        WireCodec.WriteList(writer, EventFurni);
        writer.WriteInt32s(SelectedAvatars);
        writer.WriteInt32s(SelectedFurni);
        WireCodec.WriteList(writer, Picked);
        WireCodec.WriteList(writer, Avatars);
        writer.WriteBool(GameRunning);
        WireCodec.WriteList(writer, Teams);
    }

    public static WiredHookRequest Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32s(),
            reader.ReadString(),
            reader.ReadInt32s(),
            reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadByte(),
            reader.ReadInt64(),
            reader.ReadString(),
            reader.ReadInt32(),
            WireCodec.ReadList<WiredAvatar>(ref reader, 42),
            WireCodec.ReadList<FurniSnapshot>(ref reader, 52),
            reader.ReadInt32s(),
            reader.ReadInt32s(),
            WireCodec.ReadList<FurniSnapshot>(ref reader, 52),
            WireCodec.ReadList<WiredAvatar>(ref reader, 42),
            reader.ReadBool(),
            WireCodec.ReadList<WiredTeam>(ref reader, 9));
}

internal readonly record struct WiredAction(WiredActionKind Kind, int Avatar, int Furni, int X, int Y, int Number, string Text) : IWireBody<WiredAction>
{
    public void Write(WireWriter writer)
    {
        writer.WriteByte((byte)Kind);
        writer.WriteInt32(Avatar);
        writer.WriteInt32(Furni);
        writer.WriteInt32(X);
        writer.WriteInt32(Y);
        writer.WriteInt32(Number);
        writer.WriteString(Text);
    }

    public static WiredAction Read(ref WireReader reader) =>
        new(WireCodec.Known((WiredActionKind)reader.ReadByte()),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadString());
}

internal readonly record struct WiredHookAnswer(byte[] Passes, WiredAction[] Actions) : IWireBody<WiredHookAnswer>
{
    public void Write(WireWriter writer)
    {
        writer.WriteBytes(Passes);
        WireCodec.WriteList(writer, Actions);
    }

    public static WiredHookAnswer Read(ref WireReader reader) =>
        new(reader.ReadBytes().ToArray(),
            WireCodec.ReadList<WiredAction>(ref reader, 25));
}

internal readonly record struct WiredTriggerFire(int RoomId, string Name, int Avatar, int Furni, int Key) : IWireBody<WiredTriggerFire>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(RoomId);
        writer.WriteString(Name);
        writer.WriteInt32(Avatar);
        writer.WriteInt32(Furni);
        writer.WriteInt32(Key);
    }

    public static WiredTriggerFire Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct FurniInteractionSpec(string Name, ushort Handler, int Needs, FurniHookStep Steps) : IWireBody<FurniInteractionSpec>
{
    public void Write(WireWriter writer)
    {
        writer.WriteString(Name);
        writer.WriteUInt16(Handler);
        writer.WriteInt32(Needs);
        writer.WriteByte((byte)Steps);
    }

    public static FurniInteractionSpec Read(ref WireReader reader) =>
        new(reader.ReadString(),
            reader.ReadUInt16(),
            reader.ReadInt32(),
            // A set of flags, so Known would refuse it. The registration refuses unknown steps with a reason.
            (FurniHookStep)reader.ReadByte());
}

internal readonly record struct BallSpec(string Name, int KickPower, int DribblePower, int StepMilliseconds, string[] States, int AvatarPass, int AvatarStop, int AvatarBounce, int MaxTurns, int GoalFlashMilliseconds) : IWireBody<BallSpec>
{
    public void Write(WireWriter writer)
    {
        writer.WriteString(Name);
        writer.WriteInt32(KickPower);
        writer.WriteInt32(DribblePower);
        writer.WriteInt32(StepMilliseconds);
        writer.WriteStrings(States);
        writer.WriteInt32(AvatarPass);
        writer.WriteInt32(AvatarStop);
        writer.WriteInt32(AvatarBounce);
        writer.WriteInt32(MaxTurns);
        writer.WriteInt32(GoalFlashMilliseconds);
    }

    public static BallSpec Read(ref WireReader reader) =>
        new(reader.ReadString(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadStrings(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct FurniRowSpec(string ItemName, string InteractionName, string PublicName, byte Kind, int Width, int Length, bool CanWalk, bool CanSit, bool CanStack) : IWireBody<FurniRowSpec>
{
    public void Write(WireWriter writer)
    {
        writer.WriteString(ItemName);
        writer.WriteString(InteractionName);
        writer.WriteString(PublicName);
        writer.WriteByte(Kind);
        writer.WriteInt32(Width);
        writer.WriteInt32(Length);
        writer.WriteBool(CanWalk);
        writer.WriteBool(CanSit);
        writer.WriteBool(CanStack);
    }

    public static FurniRowSpec Read(ref WireReader reader) =>
        new(reader.ReadString(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadByte(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadBool(),
            reader.ReadBool(),
            reader.ReadBool());
}

internal readonly record struct FurniRegistration(FurniInteractionSpec[] Interactions, BallSpec[] Balls, FurniRowSpec[] Rows) : IWireBody<FurniRegistration>
{
    public void Write(WireWriter writer)
    {
        WireCodec.WriteList(writer, Interactions);
        WireCodec.WriteList(writer, Balls);
        WireCodec.WriteList(writer, Rows);
    }

    public static FurniRegistration Read(ref WireReader reader) =>
        new(WireCodec.ReadList<FurniInteractionSpec>(ref reader, 11),
            WireCodec.ReadList<BallSpec>(ref reader, 40),
            WireCodec.ReadList<FurniRowSpec>(ref reader, 24));
}

internal readonly record struct FurniRegistrationOutcomes(RegistrationOutcome[] Interactions, RegistrationOutcome[] Balls, RegistrationOutcome[] Rows) : IWireBody<FurniRegistrationOutcomes>
{
    public void Write(WireWriter writer)
    {
        WireCodec.WriteList(writer, Interactions);
        WireCodec.WriteList(writer, Balls);
        WireCodec.WriteList(writer, Rows);
    }

    public static FurniRegistrationOutcomes Read(ref WireReader reader) =>
        new(WireCodec.ReadList<RegistrationOutcome>(ref reader, 9),
            WireCodec.ReadList<RegistrationOutcome>(ref reader, 9),
            WireCodec.ReadList<RegistrationOutcome>(ref reader, 9));
}

internal readonly record struct BallList(BallSpec[] Balls) : IWireBody<BallList>
{
    public void Write(WireWriter writer)
    {
        WireCodec.WriteList(writer, Balls);
    }

    public static BallList Read(ref WireReader reader) => new(WireCodec.ReadList<BallSpec>(ref reader, 40));
}

internal readonly record struct FurniHookRequest(FurniHookStep Step, int RoomId, FurniSnapshot Furni, WiredAvatar[] Avatar, int PlayerId, int Request, bool HasRights, int FromX, int FromY, int FromRotation) : IWireBody<FurniHookRequest>
{
    public void Write(WireWriter writer)
    {
        writer.WriteByte((byte)Step);
        writer.WriteInt32(RoomId);
        Furni.Write(writer);
        WireCodec.WriteList(writer, Avatar);
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(Request);
        writer.WriteBool(HasRights);
        writer.WriteInt32(FromX);
        writer.WriteInt32(FromY);
        writer.WriteInt32(FromRotation);
    }

    public static FurniHookRequest Read(ref WireReader reader) =>
        new(WireCodec.Known((FurniHookStep)reader.ReadByte()),
            reader.ReadInt32(),
            FurniSnapshot.Read(ref reader),
            WireCodec.ReadList<WiredAvatar>(ref reader, 42),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadBool(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct BallGoal(int RoomId, FurniSnapshot Ball, byte Team, int PlayerId) : IWireBody<BallGoal>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(RoomId);
        Ball.Write(writer);
        writer.WriteByte(Team);
        writer.WriteInt32(PlayerId);
    }

    public static BallGoal Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            FurniSnapshot.Read(ref reader),
            reader.ReadByte(),
            reader.ReadInt32());
}

internal readonly record struct RoomQuery(int RoomId) : IWireBody<RoomQuery>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(RoomId);
    }

    public static RoomQuery Read(ref WireReader reader) => new(reader.ReadInt32());
}

internal readonly record struct RoomRow(int Id, string Name, int OwnerId, string OwnerName) : IWireBody<RoomRow>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(Id);
        writer.WriteString(Name);
        writer.WriteInt32(OwnerId);
        writer.WriteString(OwnerName);
    }

    public static RoomRow Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadInt32(),
            reader.ReadString());
}

internal readonly record struct TileRow(int X, int Y, double Height, bool Walkable) : IWireBody<TileRow>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(X);
        writer.WriteInt32(Y);
        writer.WriteDouble(Height);
        writer.WriteBool(Walkable);
    }

    public static TileRow Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadDouble(),
            reader.ReadBool());
}

internal readonly record struct RoomSnapshotRow(RoomRow Room, int Width, int Length, TileRow[] Tiles, WiredAvatar[] Avatars, FurniSnapshot[] Furni, bool GameRunning, WiredTeam[] Teams) : IWireBody<RoomSnapshotRow>
{
    public void Write(WireWriter writer)
    {
        Room.Write(writer);
        writer.WriteInt32(Width);
        writer.WriteInt32(Length);
        WireCodec.WriteList(writer, Tiles);
        WireCodec.WriteList(writer, Avatars);
        WireCodec.WriteList(writer, Furni);
        writer.WriteBool(GameRunning);
        WireCodec.WriteList(writer, Teams);
    }

    public static RoomSnapshotRow Read(ref WireReader reader) =>
        new(RoomRow.Read(ref reader),
            reader.ReadInt32(),
            reader.ReadInt32(),
            WireCodec.ReadList<TileRow>(ref reader, 17),
            WireCodec.ReadList<WiredAvatar>(ref reader, 42),
            WireCodec.ReadList<FurniSnapshot>(ref reader, 52),
            reader.ReadBool(),
            WireCodec.ReadList<WiredTeam>(ref reader, 9));
}

internal readonly record struct FurniPlaceRow(int DefinitionId, int X, int Y, int Rotation, string State, bool HasHeight, double Height) : IWireBody<FurniPlaceRow>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(DefinitionId);
        writer.WriteInt32(X);
        writer.WriteInt32(Y);
        writer.WriteInt32(Rotation);
        writer.WriteString(State);
        writer.WriteBool(HasHeight);
        writer.WriteDouble(Height);
    }

    public static FurniPlaceRow Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadBool(),
            reader.ReadDouble());
}

internal readonly record struct FurniPlaceBatch(int RoomId, int PlayerId, FurniPlaceRow[] Furni) : IWireBody<FurniPlaceBatch>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(RoomId);
        writer.WriteInt32(PlayerId);
        WireCodec.WriteList(writer, Furni);
    }

    public static FurniPlaceBatch Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            WireCodec.ReadList<FurniPlaceRow>(ref reader, 29));
}

internal readonly record struct FurniMoveRow(int FurniId, int X, int Y, int Rotation, string State = "", bool HasHeight = false, double Height = 0) : IWireBody<FurniMoveRow>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(FurniId);
        writer.WriteInt32(X);
        writer.WriteInt32(Y);
        writer.WriteInt32(Rotation);
        writer.WriteString(State);
        writer.WriteBool(HasHeight);
        writer.WriteDouble(Height);
    }

    public static FurniMoveRow Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadBool(),
            reader.ReadDouble());
}

internal readonly record struct FurniMoveBatch(int RoomId, int PlayerId, FurniMoveRow[] Furni) : IWireBody<FurniMoveBatch>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(RoomId);
        writer.WriteInt32(PlayerId);
        WireCodec.WriteList(writer, Furni);
    }

    public static FurniMoveBatch Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            WireCodec.ReadList<FurniMoveRow>(ref reader, 29));
}

internal readonly record struct FurniPickUpBatch(int RoomId, int PlayerId, int[] FurniIds) : IWireBody<FurniPickUpBatch>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(RoomId);
        writer.WriteInt32(PlayerId);
        writer.WriteInt32s(FurniIds);
    }

    public static FurniPickUpBatch Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32s());
}

internal readonly record struct BatchFailure(int Index, string Reason) : IWireBody<BatchFailure>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(Index);
        writer.WriteString(Reason);
    }

    public static BatchFailure Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString());
}

internal readonly record struct BatchAnswer(int Done, BatchFailure[] Failures) : IWireBody<BatchAnswer>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(Done);
        WireCodec.WriteList(writer, Failures);
    }

    public static BatchAnswer Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            WireCodec.ReadList<BatchFailure>(ref reader, 8));
}

internal readonly record struct RoomCreation(int OwnerId, string Name, string Model) : IWireBody<RoomCreation>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(OwnerId);
        writer.WriteString(Name);
        writer.WriteString(Model);
    }

    public static RoomCreation Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadString());
}

internal readonly record struct RoomCopyRequest(int RoomId, int NewOwnerId, string Name, bool WithFurni) : IWireBody<RoomCopyRequest>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(RoomId);
        writer.WriteInt32(NewOwnerId);
        writer.WriteString(Name);
        writer.WriteBool(WithFurni);
    }

    public static RoomCopyRequest Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadBool());
}

internal readonly record struct RoomCopyAnswer(int RoomId, int FurniCopied, int FurniLeftOut) : IWireBody<RoomCopyAnswer>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(RoomId);
        writer.WriteInt32(FurniCopied);
        writer.WriteInt32(FurniLeftOut);
    }

    public static RoomCopyAnswer Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct RoomOwnerChange(int RoomId, int NewOwnerId) : IWireBody<RoomOwnerChange>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(RoomId);
        writer.WriteInt32(NewOwnerId);
    }

    public static RoomOwnerChange Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct PlayerSend(int PlayerId, int RoomId) : IWireBody<PlayerSend>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(PlayerId);
        writer.WriteInt32(RoomId);
    }

    public static PlayerSend Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32());
}

internal readonly record struct FurniDefinitionQuery(int Id, string ItemName) : IWireBody<FurniDefinitionQuery>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(Id);
        writer.WriteString(ItemName);
    }

    public static FurniDefinitionQuery Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString());
}

internal readonly record struct CatalogQuery(int AfterId) : IWireBody<CatalogQuery>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(AfterId);
    }

    public static CatalogQuery Read(ref WireReader reader) => new(reader.ReadInt32());
}

internal readonly record struct CatalogPageRow(int Id, int ParentId, string Caption, string[] Texts, string RequiredPermission = "", bool IsSwitchedOn = true, int RequiredClubLevel = 0) : IWireBody<CatalogPageRow>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(Id);
        writer.WriteInt32(ParentId);
        writer.WriteString(Caption);
        writer.WriteStrings(Texts);
        writer.WriteString(RequiredPermission);
        writer.WriteBool(IsSwitchedOn);
        writer.WriteInt32(RequiredClubLevel);
    }

    public static CatalogPageRow Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadString(),
            reader.ReadStrings(),
            reader.ReadString(),
            reader.ReadBool(),
            reader.ReadInt32());
}

internal readonly record struct CatalogPart(int Revision, bool More, CatalogPageRow[] Pages) : IWireBody<CatalogPart>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(Revision);
        writer.WriteBool(More);
        WireCodec.WriteList(writer, Pages);
    }

    public static CatalogPart Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadBool(),
            WireCodec.ReadList<CatalogPageRow>(ref reader, 25));
}

internal readonly record struct WordFilterQuery(int RoomId, string Text) : IWireBody<WordFilterQuery>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(RoomId);
        writer.WriteString(Text);
    }

    public static WordFilterQuery Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadString());
}

internal readonly record struct WordFilterAnswer(string Text, bool HasBannedWord) : IWireBody<WordFilterAnswer>
{
    public void Write(WireWriter writer)
    {
        writer.WriteString(Text);
        writer.WriteBool(HasBannedWord);
    }

    public static WordFilterAnswer Read(ref WireReader reader) =>
        new(reader.ReadString(),
            reader.ReadBool());
}

internal readonly record struct WordFilterHideQuery(string Text, int[] PlayerIds) : IWireBody<WordFilterHideQuery>
{
    public void Write(WireWriter writer)
    {
        writer.WriteString(Text);
        writer.WriteInt32s(PlayerIds);
    }

    public static WordFilterHideQuery Read(ref WireReader reader) =>
        new(reader.ReadString(),
            reader.ReadInt32s());
}

internal readonly record struct WordFilterHideAnswer(PlayerText[] Texts) : IWireBody<WordFilterHideAnswer>
{
    public void Write(WireWriter writer)
    {
        WireCodec.WriteList(writer, Texts);
    }

    public static WordFilterHideAnswer Read(ref WireReader reader) => new(WireCodec.ReadList<PlayerText>(ref reader, 8));
}

internal readonly record struct TemporaryAvatarRow(byte Kind, string Name, string Look, string Gender, bool OnHorse) : IWireBody<TemporaryAvatarRow>
{
    public void Write(WireWriter writer)
    {
        writer.WriteByte(Kind);
        writer.WriteString(Name);
        writer.WriteString(Look);
        writer.WriteString(Gender);
        writer.WriteBool(OnHorse);
    }

    public static TemporaryAvatarRow Read(ref WireReader reader) =>
        new(reader.ReadByte(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadString(),
            reader.ReadBool());
}

internal readonly record struct TemporaryAvatarAdd(int RoomId, bool HasTile, int X, int Y, int Rotation, TemporaryAvatarRow[] Avatars) : IWireBody<TemporaryAvatarAdd>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(RoomId);
        writer.WriteBool(HasTile);
        writer.WriteInt32(X);
        writer.WriteInt32(Y);
        writer.WriteInt32(Rotation);
        WireCodec.WriteList(writer, Avatars);
    }

    public static TemporaryAvatarAdd Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadBool(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            WireCodec.ReadList<TemporaryAvatarRow>(ref reader, 14));
}

internal readonly record struct TemporaryAvatarIds(int[] Ids) : IWireBody<TemporaryAvatarIds>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32s(Ids);
    }

    public static TemporaryAvatarIds Read(ref WireReader reader) => new(reader.ReadInt32s());
}

internal readonly record struct TemporaryAvatarRemove(int RoomId, bool All, int[] Ids) : IWireBody<TemporaryAvatarRemove>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(RoomId);
        writer.WriteBool(All);
        writer.WriteInt32s(Ids);
    }

    public static TemporaryAvatarRemove Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadBool(),
            reader.ReadInt32s());
}

internal readonly record struct TemporaryAvatarCount(int Count) : IWireBody<TemporaryAvatarCount>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(Count);
    }

    public static TemporaryAvatarCount Read(ref WireReader reader) => new(reader.ReadInt32());
}

internal readonly record struct TemporaryAvatarOrderRow(int Avatar, bool HasTile, int X, int Y, string Say) : IWireBody<TemporaryAvatarOrderRow>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(Avatar);
        writer.WriteBool(HasTile);
        writer.WriteInt32(X);
        writer.WriteInt32(Y);
        writer.WriteString(Say);
    }

    public static TemporaryAvatarOrderRow Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            reader.ReadBool(),
            reader.ReadInt32(),
            reader.ReadInt32(),
            reader.ReadString());
}

internal readonly record struct TemporaryAvatarOrderBatch(int RoomId, TemporaryAvatarOrderRow[] Orders) : IWireBody<TemporaryAvatarOrderBatch>
{
    public void Write(WireWriter writer)
    {
        writer.WriteInt32(RoomId);
        WireCodec.WriteList(writer, Orders);
    }

    public static TemporaryAvatarOrderBatch Read(ref WireReader reader) =>
        new(reader.ReadInt32(),
            WireCodec.ReadList<TemporaryAvatarOrderRow>(ref reader, 17));
}
