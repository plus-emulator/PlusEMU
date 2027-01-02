using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>A helper accepted: both players with their names and looks.</summary>
public sealed class GuideSessionStartedComposer(HelpParty requester, HelpParty helper) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.GuideSessionStartedComposer;

    public void Compose(IOutgoingPacket packet)
    {
        Write(packet, requester);
        Write(packet, helper);
    }

    private static void Write(IOutgoingPacket packet, HelpParty party)
    {
        packet.WriteInteger(party.UserId);
        packet.WriteString(party.Name);
        packet.WriteString(party.Figure);
    }
}
