using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Talents;

/// <summary>The level of the player on a talent track, and the highest level of the track.</summary>
public sealed class TalentTrackLevelComposer(string track, int level, int maxLevel) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.TalentTrackLevelComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteString(track);
        packet.WriteInteger(level);
        packet.WriteInteger(maxLevel);
    }
}
