using Plus.HabboHotel.RoomCompetitions;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.Competitions;

internal sealed class CompetitionRoomsSearchEvent(IRoomCompetitions competitions) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        competitions.ShowRooms(session, packet.ReadInt(), packet.ReadInt());

        return Task.CompletedTask;
    }
}
