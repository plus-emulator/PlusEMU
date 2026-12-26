using Plus.Core;
using Plus.Plugin.Protocol;

namespace Plus.Communication.Worker;

internal enum Operation : byte
{
    Open,
    Packet,
    Close,
    Identity,
    Resume,
    ConsoleLine,
    Schedule,
    Stop,
    Ready,
    CheckHealth,
    Healthy,
    StuckRoom
}

internal readonly record struct GameMessage(Operation Kind, Guid Client = default, uint Number = 0, ReadOnlyMemory<byte> Data = default) : IWireMessage<GameMessage>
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
        new(input, output, HabboHotel.GameClients.GameClient.SendBufferLimit + 64, "game", sendQueueBytes: 256 * 1024 * 1024);
}

internal sealed record OpenClient(string Address, bool Visitor, bool Flash, bool HotelView, byte[]? State);
internal sealed record WorkerStart(bool Restarting, Dictionary<uint, DateTimeOffset> BlockedRooms)
{
    public ShutdownPlan? Pending { get; set; }
}
