using Plus.HabboHotel.RoomCompetitions;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.Competitions;

internal sealed class RoomCompetitionInitEvent(IRoomCompetitions competitions) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        competitions.Invite(session);

        return Task.CompletedTask;
    }
}
