using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Users.Newcomers.Guide;

namespace Plus.Communication.Packets.Incoming.Rooms.AI.Bots;

internal sealed class SaveBotActionEvent(IBotManagementService bots, INewcomerJourneyService journeys) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var request = new BotActionRequest(packet.ReadInt(), (BotAction)packet.ReadInt(), packet.ReadString());

        if (request.Action is BotAction.Proceed or BotAction.Tour) {
            return journeys.Choose(session, request.BotId, (short)request.Action, request.Data);
        }

        bots.SaveAction(session, request);

        return Task.CompletedTask;
    }
}
