using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.Raids;

namespace Plus.Communication.Packets.Incoming.Rooms.Raids;

public sealed class GetRaidProtectionSettingsEvent(IRaidProtectionService raids) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        raids.SendSettings(session, packet.ReadUInt());

        return Task.CompletedTask;
    }
}
