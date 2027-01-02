using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>The result of a chat review with the vote of the receiver and of the other guardians.</summary>
public sealed class ChatReviewSessionResultsComposer(ChatVote verdict, ChatVote ownVote, IReadOnlyList<ReviewSeatStatus> others) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.ChatReviewSessionResultsComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger((int)verdict);
        packet.WriteInteger((int)ownVote);
        packet.WriteInteger(others.Count);

        foreach (var status in others) {
            packet.WriteInteger((int)status);
        }
    }
}
