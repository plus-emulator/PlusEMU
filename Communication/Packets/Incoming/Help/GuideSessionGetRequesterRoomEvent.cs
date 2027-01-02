using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Incoming.Help;

/// <summary>A helper wants to visit the player who asked.</summary>
internal sealed class GuideSessionGetRequesterRoomEvent(IHelpService help) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        help.ShowRequesterRoom(session);

        return Task.CompletedTask;
    }
}
