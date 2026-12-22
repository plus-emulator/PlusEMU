using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Groups;

/// <summary>Asks the client to load the details of the group again.</summary>
public sealed class GroupDetailsChangedComposer(int groupId) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.GroupDetailsChangedComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteInteger(groupId);
}
