using Plus.Core;
using Plus.Plugin.Protocol;

namespace Plus.Communication.Worker;

internal enum Operation : byte
{
    Open, // Host sends OpenClient JSON. Worker confirms it can receive packets.
    Packet, // Host sends the internal header in Number and the body in Data. Worker sends the whole frame.
    Close,
    Identity, // Session JSON before login.
    Resume, // Authenticated session JSON, including the current room.
    ConsoleLine,
    Schedule, // ShutdownPlan JSON or null to cancel.
    Stop,
    Ready, // Ready, CheckHealth and Healthy set Number to 1 when the sender is debugging.
    CheckHealth,
    Healthy,
    StuckRoom, // Number is the room ID.
    SharedPacket,
    RepeatPacket
}

internal readonly record struct GameMessage(Operation Kind, Guid Client = default, uint Number = 0, Memory<byte> Data = default) : IWireMessage<GameMessage>
{
    public static MessageKind Wire => MessageKind.Game;

    public void Write(WireWriter writer)
    {
        writer.WriteByte((byte)Kind);
        Span<byte> id = stackalloc byte[16];
        Client.TryWriteBytes(id);
        writer.WriteBytes(id);
        writer.WriteUInt32(Number);
        writer.WriteBytes(Data.Span);
    }

    public static GameMessage Read(ref WireReader reader) =>
        new((Operation)reader.ReadByte(), new Guid(reader.ReadBytes()), reader.ReadUInt32(), reader.ReadBytes().ToArray());

    internal static FrameConnection Connect(Stream input, Stream output) =>
        new(new BufferedStream(input, 16 * 1024), output, HabboHotel.GameClients.GameClient.SendBufferLimit + 64, "game", sendQueueBytes: 256 * 1024 * 1024);
}

internal sealed record OpenClient(string Address, bool Visitor, bool Flash, bool HotelView, ReadOnlyMemory<byte>? State, bool Older = false);
internal sealed record WorkerStart(bool Restarting, Dictionary<uint, DateTimeOffset> BlockedRooms)
{
    public ShutdownPlan? Pending { get; set; }
}
