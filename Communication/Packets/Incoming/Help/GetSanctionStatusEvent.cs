using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation.Sanctions;

namespace Plus.Communication.Packets.Incoming.Help;

internal sealed class GetSanctionStatusEvent(IPlayerSanctionService sanctions) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        sanctions.ShowOwn(session);

        return Task.CompletedTask;
    }
}
