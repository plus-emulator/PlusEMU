using Plus.Database;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms.Chat.Commands.User;

internal class MutePetsCommand : IChatCommand
{
    private readonly IDatabase _database;
    public string Key => "mutepets";

    public string Parameters => "";

    public string Description => "Ignore bot chat or enable it again.";

    public MutePetsCommand(IDatabase database)
    {
        _database = database;
    }

    public void Execute(GameClient session, Room room, string[] parameters)
    {
        var muted = !session.GetHabbo().AllowPetSpeech;
        using var connection = _database.Connection();
        UserCommandStore.SetPetsMuted(connection, session.GetHabbo().Id, muted);
        session.GetHabbo().AllowPetSpeech = muted;

        if (muted) {
            session.SendWhisper("Change successful, you can no longer see speech from pets.");
        }
        else {
            session.SendWhisper("Change successful, you can now see speech from pets.");
        }
    }
}
