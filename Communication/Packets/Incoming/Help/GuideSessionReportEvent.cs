using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Incoming.Help;

/// <summary>One of the two players reports the other one to the moderators.</summary>
internal sealed class GuideSessionReportEvent(IHelpService help) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        help.Report(session, packet.ReadString());

        return Task.CompletedTask;
    }
}
