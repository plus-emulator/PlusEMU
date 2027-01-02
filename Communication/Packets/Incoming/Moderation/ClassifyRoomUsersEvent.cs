using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;

namespace Plus.Communication.Packets.Incoming.Moderation;

internal sealed class ClassifyRoomUsersEvent(IUserClassificationService classifications) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        classifications.ShowRoom(session, packet.ReadString());

        return Task.CompletedTask;
    }
}
