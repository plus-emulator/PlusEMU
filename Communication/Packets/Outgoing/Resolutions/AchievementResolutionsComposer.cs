using Plus.HabboHotel.Achievements.Resolutions;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Resolutions;

public sealed class AchievementResolutionsComposer(uint itemId, IReadOnlyCollection<ResolutionChoice> choices, int secondsToFinish) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.AchievementResolutionsComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteUInteger(itemId);
        packet.WriteInteger(choices.Count);

        foreach (var choice in choices) {
            packet.WriteInteger(choice.AchievementId);
            packet.WriteInteger(choice.Level);
            packet.WriteString(choice.Badge);
            packet.WriteInteger(choice.TargetLevel);
            packet.WriteInteger((int)choice.State);
        }

        packet.WriteInteger(secondsToFinish);
    }
}
