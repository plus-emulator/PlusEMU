using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>A chat line of a help session, also to the player who wrote it.</summary>
public sealed class GuideSessionMessageComposer(string message, int senderId) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.GuideSessionMessageComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteString(message);
        packet.WriteInteger(senderId);
    }
}
