using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Messenger;

namespace Plus.Communication.Packets.Outgoing.FriendList;

public class MessengerInitComposer(int limit, MessengerCategories? categories = null) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.MessengerInitComposer;
    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(limit);
        packet.WriteInteger(limit);
        packet.WriteInteger(limit);
        MessengerCategoryWire.Write(packet, categories ?? MessengerCategories.None);
    }
}
