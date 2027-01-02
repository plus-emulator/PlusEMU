using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Quests;

namespace Plus.Communication.Packets.Incoming.Quests;

internal sealed class GetSeasonalCalendarDailyOfferEvent(ISeasonalQuests quests) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        quests.ShowDailyOffer(session);

        return Task.CompletedTask;
    }
}
