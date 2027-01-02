using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>The other player of a help session started or stopped typing.</summary>
public sealed class GuideSessionPartnerIsTypingComposer(bool isTyping) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.GuideSessionPartnerIsTypingComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteBoolean(isTyping);
}
