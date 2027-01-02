using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Newcomers.Guide;

namespace Plus.Communication.Packets.Incoming.Newcomers;

/// <summary>The answer to the gift offer for a player who never had the gifts of the first days. The hotel asks for no phone number.</summary>
internal class SetPhoneNumberVerificationStatusEvent(INewcomerJourneyService journeys) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        journeys.AnswerOldPlayerOffer(session, (OldPlayerAnswer)packet.ReadInt());

        return Task.CompletedTask;
    }
}
