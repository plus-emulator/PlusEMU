using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.TreasureHunts;

namespace Plus.Communication.Packets.Incoming.TreasureHunts;

internal sealed class ProgressTreasureHuntEvent(ITreasureHunts hunts) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        hunts.FindStep(session, packet.ReadString(), packet.ReadString());

        return Task.CompletedTask;
    }
}
