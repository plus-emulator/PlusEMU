using Plus.Database;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms.Chat.Commands.User;

internal class DisableMimicCommand : IChatCommand
{
    private readonly IDatabase _database;
    public string Key => "disablemimic";

    public string Parameters => "";

    public string Description => "Allows you to disable the ability to be mimiced or to enable the ability to be mimiced.";

    public DisableMimicCommand(IDatabase database)
    {
        _database = database;
    }

    public void Execute(GameClient session, Room room, string[] parameters)
    {
        var habbo = session.GetHabbo();
        var value = !habbo.AllowMimic;
        using var connection = _database.Connection();

        if (!UserCommandStore.SetMimicAllowed(connection, habbo.Id, value)) {
            throw new InvalidOperationException("User settings were not persisted.");
        }

        habbo.AllowMimic = value;
        session.SendWhisper($"You're {(value ? "now" : "no longer")} able to be mimiced.");
    }
}
