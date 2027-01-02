using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Incoming.Help;

/// <summary>A helper invites the player who asked to the room of the helper.</summary>
internal sealed class GuideSessionInviteRequesterEvent(IHelpService help) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        help.InviteRequester(session);

        return Task.CompletedTask;
    }
}
