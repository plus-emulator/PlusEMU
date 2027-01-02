using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Filtering;

namespace Plus.Communication.Packets.Incoming.Users;

internal sealed class AddCustomFilterWordEvent(IPersonalWordFilterService filter) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet) => filter.Add(session, packet.ReadString());
}
