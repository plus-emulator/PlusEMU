using System.Collections.Immutable;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.Queue;

namespace Plus.Communication.Packets.Outgoing.Rooms.Queue;

/// <summary>The places of this player in the lines of a room. The first line is the one the player stands in.</summary>
public sealed class RoomQueueStatusComposer(uint roomId, ImmutableArray<RoomQueueLine> lines) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.RoomQueueStatusComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteUInteger(roomId);
        packet.WriteInteger(lines.Length);

        foreach (var line in lines) {
            packet.WriteString(line.Target == RoomQueueTarget.Visitors ? "visitors" : "spectators");
            packet.WriteInteger((int)line.Target);
            packet.WriteInteger(line.ClubPlace == null ? 1 : 2);

            if (line.ClubPlace is { } clubPlace) {
                packet.WriteString("c");
                packet.WriteInteger(clubPlace);
            }

            packet.WriteString("d");
            packet.WriteInteger(line.Place);
        }
    }
}
