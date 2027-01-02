using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Incoming.Help;

/// <summary>The player who asked rates the helper. The helper sends it to close the case.</summary>
internal sealed class GuideSessionFeedbackEvent(IHelpService help) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        help.CloseWithFeedback(session, packet.ReadBool());

        return Task.CompletedTask;
    }
}
