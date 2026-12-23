using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Messenger;

namespace Plus.Communication.Packets.Outgoing.FriendList;

internal static class MessengerCategoryWire
{
    public static void Write(IOutgoingPacket packet, MessengerCategories categories)
    {
        packet.WriteInteger(categories.Categories.Length);

        foreach (var category in categories.Categories) {
            packet.WriteInteger(category.Id);
            packet.WriteString(category.Name);
        }
    }
}
