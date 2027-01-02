using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Incoming.Help;

/// <summary>The vote of a guardian.</summary>
internal sealed class ChatReviewGuideVoteEvent(IChatReviewService reviews) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        reviews.Vote(session, packet.ReadInt());

        return Task.CompletedTask;
    }
}
