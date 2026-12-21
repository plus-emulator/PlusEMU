using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Users;

/// <summary>The ids of the users this user blocked.</summary>
public class BlockListComposer(IReadOnlyCollection<int> blockedUsers) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.BlockListComposer;

    public void Compose(IOutgoingPacket packet) => throw new NotImplementedException();
}
