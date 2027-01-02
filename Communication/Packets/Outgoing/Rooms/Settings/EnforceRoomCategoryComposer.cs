using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Rooms.Settings;

/// <summary>Asks the owner of the current room for a category. The client does not read the value.</summary>
public sealed class EnforceRoomCategoryComposer : IServerPacket
{
    public uint MessageId => ServerPacketHeader.EnforceRoomCategoryComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteInteger(1);
}
