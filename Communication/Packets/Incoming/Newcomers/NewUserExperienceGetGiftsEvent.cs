using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Newcomers.Gifts;
using Plus.HabboHotel.Users.Newcomers.Guide;

namespace Plus.Communication.Packets.Incoming.Newcomers;

internal class NewUserExperienceGetGiftsEvent(INewcomerJourneyService journeys) : IPacketEvent
{
    private const int FieldsPerChoice = 3;
    private const int MostChoices = 50;

    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var fields = packet.ReadInt();

        if (fields <= 0 || fields > MostChoices * FieldsPerChoice || fields % FieldsPerChoice != 0) {
            return Task.CompletedTask;
        }

        var choices = new NewcomerGiftChoice[fields / FieldsPerChoice];

        for (var i = 0; i < choices.Length; i++) {
            choices[i] = new(packet.ReadInt(), packet.ReadInt(), packet.ReadInt());
        }

        return journeys.TakeGifts(session, choices);
    }
}
