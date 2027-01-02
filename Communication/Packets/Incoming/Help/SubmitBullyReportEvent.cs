using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Incoming.Help;

/// <summary>A player reports a bully. Older clients do not send the room.</summary>
internal sealed class SubmitBullyReportEvent(IChatReviewService reviews) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var suspectId = packet.ReadInt();
        var roomId = packet.HasDataRemaining() ? packet.ReadInt() : 0;
        reviews.Submit(session, suspectId, roomId);

        return Task.CompletedTask;
    }
}
