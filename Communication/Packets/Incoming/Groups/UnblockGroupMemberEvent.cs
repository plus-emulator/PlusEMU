using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Groups;

namespace Plus.Communication.Packets.Incoming.Groups;

internal class UnblockGroupMemberEvent(IGroupMembershipMutationService groups) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet) =>
        groups.Unblock(session, packet.ReadInt(), packet.ReadInt());
}
