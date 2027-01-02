using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Filtering;

namespace Plus.Communication.Packets.Incoming.Users;

internal sealed class GetCustomFilterEvent(IPersonalWordFilterService filter) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        filter.Show(session);

        return Task.CompletedTask;
    }
}
