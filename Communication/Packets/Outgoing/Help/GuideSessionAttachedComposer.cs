using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>A request for help. The wait time is the time to answer for the helper, and the expected waiting time for the player who asks.</summary>
public sealed class GuideSessionAttachedComposer(bool asHelper, HelpRequestType type, string description, int waitSeconds) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.GuideSessionAttachedComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteBoolean(asHelper);
        packet.WriteInteger((int)type);
        packet.WriteString(description);
        packet.WriteInteger(waitSeconds);
    }
}
