using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.LandingView;

public sealed class CommunityVoteReceivedComposer(bool isCounted) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.CommunityVoteReceivedComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteBoolean(isCounted);
    }
}
