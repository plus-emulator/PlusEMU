using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;

namespace Plus.Communication.Packets.Incoming.Rooms.Settings;

internal sealed class SaveEnforcedCategorySettingsEvent(IRoomManager rooms, IRoomCategoryService categories) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        if (rooms.TryGetRoom(packet.ReadUInt(), out var room)) {
            var categoryId = packet.ReadInt();
            categories.Save(room, session, categoryId, packet.ReadInt());
        }

        return Task.CompletedTask;
    }
}
