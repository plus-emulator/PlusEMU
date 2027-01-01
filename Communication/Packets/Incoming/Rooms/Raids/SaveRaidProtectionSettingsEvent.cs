using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Raids;

namespace Plus.Communication.Packets.Incoming.Rooms.Raids;

public sealed class SaveRaidProtectionSettingsEvent(IRaidProtectionService raids) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var roomId = packet.ReadUInt();
        var settings = new RaidProtectionSettings(packet.ReadBool(), (RaidSensitivity)packet.ReadInt(), (RaidAction)packet.ReadInt(), packet.ReadInt(), packet.ReadBool(),
            packet.ReadInt(), (RaidSensitivity)packet.ReadInt());
        raids.Save(session, roomId, settings, packet.ReadBool());

        return Task.CompletedTask;
    }
}
