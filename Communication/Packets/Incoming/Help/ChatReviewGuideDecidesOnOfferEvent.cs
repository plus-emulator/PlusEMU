using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Incoming.Help;

/// <summary>A guardian accepts or skips a chat review.</summary>
internal sealed class ChatReviewGuideDecidesOnOfferEvent(IChatReviewService reviews) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        reviews.Decide(session, packet.ReadBool());

        return Task.CompletedTask;
    }
}
