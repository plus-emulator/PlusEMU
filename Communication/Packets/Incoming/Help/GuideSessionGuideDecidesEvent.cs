using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Incoming.Help;

/// <summary>A helper accepts or skips a request.</summary>
internal sealed class GuideSessionGuideDecidesEvent(IHelpService help) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        help.Decide(session, packet.ReadBool());

        return Task.CompletedTask;
    }
}
