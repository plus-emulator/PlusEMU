using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Incoming.Help;

/// <summary>A player takes back a request that no helper accepted yet.</summary>
internal sealed class GuideSessionRequesterCancelsEvent(IHelpService help) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        help.Cancel(session);

        return Task.CompletedTask;
    }
}
