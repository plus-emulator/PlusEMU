using Plus.HabboHotel.RoomCompetitions;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.Competitions;

internal sealed class ForwardToASubmittableRoomEvent(IRoomCompetitions competitions) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        competitions.VisitOwnRoom(session);

        return Task.CompletedTask;
    }
}
