using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Incoming.Help;

/// <summary>A chat line in a help session.</summary>
internal sealed class GuideSessionMessageEvent(IHelpService help) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        help.Say(session, packet.ReadString());

        return Task.CompletedTask;
    }
}
