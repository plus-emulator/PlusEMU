using Plus.HabboHotel.RoomCompetitions;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.Competitions;

internal sealed class ForwardToRandomCompetitionRoomEvent(IRoomCompetitions competitions) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        competitions.VisitRandomEntry(session, packet.ReadString());

        return Task.CompletedTask;
    }
}
