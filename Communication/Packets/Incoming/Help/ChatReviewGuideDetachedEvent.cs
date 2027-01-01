using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Incoming.Help;

/// <summary>A guardian leaves a chat review or closes the result.</summary>
internal sealed class ChatReviewGuideDetachedEvent(IChatReviewService reviews) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        reviews.Leave(session);

        return Task.CompletedTask;
    }
}
