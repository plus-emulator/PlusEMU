using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Incoming.Help;

/// <summary>A player asks for a tour or for help.</summary>
internal sealed class GuideSessionCreateEvent(IHelpService help) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        help.Ask(session, packet.ReadInt(), packet.ReadString());

        return Task.CompletedTask;
    }
}
