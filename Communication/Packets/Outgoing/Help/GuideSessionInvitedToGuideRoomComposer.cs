using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>An invitation to the room of the helper. Room 0 tells the helper that there is no room to invite to.</summary>
public sealed class GuideSessionInvitedToGuideRoomComposer(uint roomId, string roomName) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.GuideSessionInvitedToGuideRoomComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(Convert.ToInt32(roomId));
        packet.WriteString(roomName);
    }
}
