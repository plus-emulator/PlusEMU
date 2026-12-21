using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Blocks;

namespace Plus.Communication.Packets.Outgoing.Users;

/// <summary>Result, then the user's id.</summary>
public class BlockUserUpdateComposer(BlockUpdate update, int userId) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.BlockUserUpdateComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger((int)update);
        packet.WriteInteger(userId);
    }
}
