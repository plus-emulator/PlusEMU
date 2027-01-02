using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.AI;

namespace Plus.Communication.Packets.Outgoing.Rooms.AI.Bots;

/// <summary>Replaces the rows in the menu of a bot.</summary>
public sealed class BotSkillListUpdateComposer(int botId, IReadOnlyList<BotSkill> skills) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.BotSkillListUpdateComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(botId);
        packet.WriteInteger(skills.Count);

        foreach (var skill in skills) {
            packet.WriteInteger(skill.Id);
            packet.WriteString(skill.Data);
        }
    }
}
