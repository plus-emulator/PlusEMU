using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>What the guardians decided about the report of the receiver.</summary>
public sealed class GuideTicketResolutionComposer(GuideTicketResolution resolution) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.GuideTicketResolutionComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteInteger((int)resolution);
}
