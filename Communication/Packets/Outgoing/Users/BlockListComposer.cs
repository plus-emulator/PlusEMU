using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Users;

/// <summary>The ids of the users this user blocked.</summary>
public class BlockListComposer(IReadOnlyCollection<int> blockedUsers) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.BlockListComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(blockedUsers.Count);

        foreach (var userId in blockedUsers) {
            packet.WriteInteger(userId);
        }
    }
}
