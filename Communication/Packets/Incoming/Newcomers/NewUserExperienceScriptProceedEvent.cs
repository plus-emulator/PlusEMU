using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Newcomers.Guide;

namespace Plus.Communication.Packets.Incoming.Newcomers;

/// <summary>The client sends this when the player closed the last help bubble.</summary>
internal class NewUserExperienceScriptProceedEvent(INewcomerJourneyService journeys) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        journeys.CloseBubbles(session);

        return Task.CompletedTask;
    }
}
