using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Raids;

namespace Plus.Communication.Packets.Outgoing.Rooms.Raids;

public sealed class RaidProtectionSettingsComposer(RaidProtectionState state) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.RaidProtectionSettingsComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteUInteger(state.RoomId);
        Write(packet, state);
    }

    internal static void Write(IOutgoingPacket packet, RaidProtectionState state)
    {
        var settings = state.Settings;
        packet.WriteBool(settings.IsEnabled);
        packet.WriteInteger((int)settings.Sensitivity);
        packet.WriteInteger((int)settings.Action);
        packet.WriteInteger(settings.BanSeconds);
        packet.WriteBool(settings.IsGuardEnabled);
        packet.WriteInteger(settings.GuardSeconds);
        packet.WriteInteger((int)settings.GuardSensitivity);
        packet.WriteBool(state.IsRaidActive);
        packet.WriteInteger((int)(state.LastRaidAt?.ToUnixTimeSeconds() ?? 0));
    }
}
