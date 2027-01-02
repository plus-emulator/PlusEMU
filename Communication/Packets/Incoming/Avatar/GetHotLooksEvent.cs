using Plus.HabboHotel.Users.HotLooks;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Incoming.Avatar;

internal sealed class GetHotLooksEvent(IHotLookService looks) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        looks.Show(session, packet.ReadByte());

        return Task.CompletedTask;
    }
}
