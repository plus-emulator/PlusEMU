using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Incoming.Help;

/// <summary>A helper goes on or off duty, with the kinds of work to take.</summary>
internal sealed class GuideSessionOnDutyUpdateEvent(IHelperDutyService duty) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var isOnDuty = packet.ReadBool();
        var duties = (packet.ReadBool() ? HelperDuties.Tours : HelperDuties.None)
                     | (packet.ReadBool() ? HelperDuties.Help : HelperDuties.None)
                     | (packet.ReadBool() ? HelperDuties.ChatReviews : HelperDuties.None);
        duty.Update(session, isOnDuty, duties);

        return Task.CompletedTask;
    }
}
