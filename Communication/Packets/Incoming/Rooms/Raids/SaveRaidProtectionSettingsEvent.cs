using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.Raids;

namespace Plus.Communication.Packets.Incoming.Rooms.Raids;

public sealed class SaveRaidProtectionSettingsEvent(IRaidProtectionService raids) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet) => throw new NotImplementedException(raids.ToString());
}
