using Plus.HabboHotel.Earnings;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.Earnings;

internal sealed class IncomeRewardStatusEvent(IIncomeRewardService rewards) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet) => throw new NotImplementedException();
}
