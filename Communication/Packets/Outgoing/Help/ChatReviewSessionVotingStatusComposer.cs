using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>How far the other guardians of a chat review are.</summary>
public sealed class ChatReviewSessionVotingStatusComposer(IReadOnlyList<ReviewSeatStatus> others) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.ChatReviewSessionVotingStatusComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(others.Count);

        foreach (var status in others) {
            packet.WriteInteger((int)status);
        }
    }
}
