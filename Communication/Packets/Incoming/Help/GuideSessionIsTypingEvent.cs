using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Incoming.Help;

/// <summary>A player in a help session started or stopped typing.</summary>
internal sealed class GuideSessionIsTypingEvent(IHelpService help) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        help.SetTyping(session, packet.ReadBool());

        return Task.CompletedTask;
    }
}
