using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Groups;

namespace Plus.Communication.Packets.Incoming.Groups;

internal class AcceptAllGroupMembershipsEvent(IGroupMembershipMutationService groups, IGroupPresentationService presentation) : IPacketEvent
{
    public async Task Parse(GameClient session, IIncomingPacket packet)
    {
        var groupId = packet.ReadInt();

        if (await groups.AcceptAll(session, groupId)) {
            presentation.ShowMembers(session, new(groupId, 0, "", GroupMembersRequest.Requests));
        }
    }
}
