using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Catalog;

public class GiftWrappingConfigurationComposer : IServerPacket
{
    public uint MessageId => ServerPacketHeader.GiftWrappingConfigurationComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteBoolean(true);
        packet.WriteInteger(GiftWrapping.Price);
        WriteList(packet, GiftWrapping.PaidBoxes);
        WriteList(packet, GiftWrapping.BoxTypes);
        WriteList(packet, GiftWrapping.RibbonTypes);
        WriteList(packet, GiftWrapping.DefaultBoxes);
    }

    private static void WriteList(IOutgoingPacket packet, int[] values)
    {
        packet.WriteInteger(values.Length);

        foreach (var value in values) {
            packet.WriteInteger(value);
        }
    }
}
