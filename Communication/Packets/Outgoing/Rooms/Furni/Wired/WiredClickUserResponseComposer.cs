using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items.Wired.Modern.Addons;

namespace Plus.Communication.Packets.Outgoing.Rooms.Furni.Wired;

/// <summary>The answer to a click on a room unit: its room index, whether the normal menu may open, then the wired menu items.</summary>
public sealed class WiredClickUserResponseComposer(int virtualId, bool openMenu, IReadOnlyList<WiredContextMenuEntry>? menu = null) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.WiredClickUserResponseComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(virtualId);
        packet.WriteBoolean(openMenu);
        WiredFurniContextMenuComposer.WriteItems(packet, menu ?? []);
    }
}
