using System.Collections.Immutable;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;

namespace Plus.Communication.Packets.Outgoing.Moderation;

public sealed class UserClassificationComposer(ImmutableArray<UserClassification> players) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.UserClassificationComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(players.Length);

        foreach (var player in players) {
            packet.WriteInteger(player.UserId);
            packet.WriteString(player.Username);
            packet.WriteString(player.Class);
        }
    }
}
