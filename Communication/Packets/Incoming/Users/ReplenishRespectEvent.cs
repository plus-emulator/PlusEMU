using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Respect;

namespace Plus.Communication.Packets.Incoming.Users;

internal sealed class ReplenishRespectEvent(IRespectReplenishService respects) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        respects.Replenish(session);

        return Task.CompletedTask;
    }
}
