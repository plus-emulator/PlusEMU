using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Blocks;

namespace Plus.Communication.Packets.Incoming.Users;

internal sealed class BlockUserEvent(IPlayerBlockService blocks) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet) => blocks.Block(session, packet.ReadInt());
}
