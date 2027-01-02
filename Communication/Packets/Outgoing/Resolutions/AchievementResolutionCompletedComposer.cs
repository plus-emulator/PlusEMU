using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Resolutions;

public sealed class AchievementResolutionCompletedComposer(string itemName, string badge) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.AchievementResolutionCompletedComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteString(itemName);
        packet.WriteString(badge);
    }
}
