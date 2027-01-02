using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Filtering;

namespace Plus.Communication.Packets.Incoming.Users;

internal sealed class RemoveCustomFilterWordEvent(IPersonalWordFilterService filter) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet) => filter.Remove(session, packet.ReadString());
}
