using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>The room of the player who asked for help, or 0 outside a room.</summary>
public sealed class GuideSessionRequesterRoomComposer(uint roomId) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.GuideSessionRequesterRoomComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteInteger(Convert.ToInt32(roomId));
}
