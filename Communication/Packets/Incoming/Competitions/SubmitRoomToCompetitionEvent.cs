using Plus.HabboHotel.RoomCompetitions;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.Competitions;

internal sealed class SubmitRoomToCompetitionEvent(IRoomCompetitions competitions) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        competitions.Submit(session, packet.ReadString(), packet.ReadInt());

        return Task.CompletedTask;
    }
}
