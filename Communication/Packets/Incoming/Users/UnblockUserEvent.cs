using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Blocks;

namespace Plus.Communication.Packets.Incoming.Users;

internal sealed class UnblockUserEvent(IPlayerBlockService blocks) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet) => blocks.Unblock(session, packet.ReadInt());
}
