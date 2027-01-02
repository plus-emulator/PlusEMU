using System.Collections.Immutable;
using Plus.HabboHotel.Users.HotLooks;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Avatar;

public sealed class HotLooksComposer(ImmutableArray<HotLook> looks) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.HotLooksComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(looks.Length);

        foreach (var look in looks) {
            packet.WriteString(look.Gender);
            packet.WriteString(look.Figure);
        }
    }
}
