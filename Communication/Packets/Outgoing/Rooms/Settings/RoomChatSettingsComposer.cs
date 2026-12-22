using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Rooms.Settings;

public sealed class RoomChatSettingsComposer(int floodSensitivity) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.RoomChatSettingsComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteInteger(floodSensitivity);
}
