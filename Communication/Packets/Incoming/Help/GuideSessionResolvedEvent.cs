using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Incoming.Help;

/// <summary>One of the two players closes the help session.</summary>
internal sealed class GuideSessionResolvedEvent(IHelpService help) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        help.Resolve(session);

        return Task.CompletedTask;
    }
}
