using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>The help session is over.</summary>
public sealed class GuideSessionEndedComposer(HelpEnd end) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.GuideSessionEndedComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteInteger((int)end);
}
