using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;

namespace Plus.Communication.Packets.Incoming.Moderation;

internal sealed class ClassifyPeerUsersEvent(IUserClassificationService classifications) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        classifications.ShowHotel(session, packet.ReadString());

        return Task.CompletedTask;
    }
}
