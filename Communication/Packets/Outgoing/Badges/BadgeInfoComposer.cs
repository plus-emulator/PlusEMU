using Plus.HabboHotel.Badges.Rarity;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Badges;

public sealed class BadgeInfoComposer(string badgeCode, BadgeRarity rarity) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.BadgeInfoComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(0);
        packet.WriteString(badgeCode);
        packet.WriteInteger(rarity.OwnerCount);
        packet.WriteInteger((int)rarity.Tier);
    }
}
