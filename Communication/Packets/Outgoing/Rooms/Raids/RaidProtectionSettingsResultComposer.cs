using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.Raids;

namespace Plus.Communication.Packets.Outgoing.Rooms.Raids;

public sealed class RaidProtectionSettingsResultComposer(RaidProtectionResult result, RaidProtectionState state) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.RaidProtectionSettingsResultComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteUInteger(state.RoomId);
        packet.WriteInteger((int)result);
        RaidProtectionSettingsComposer.Write(packet, state);
    }
}
