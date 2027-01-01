using Plus.Database;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms.Chat.Commands.Moderator;

internal class DisableForcedFxCommand : IChatCommand
{
    private readonly IDatabase _database;
    public string Key => "forced_effects";

    public string Parameters => "";

    public string Description => "Gives you the ability to ignore or allow forced effects.";

    public DisableForcedFxCommand(IDatabase database)
    {
        _database = database;
    }

    public void Execute(GameClient session, Room room, string[] parameters)
    {
        var habbo = session.GetHabbo();
        var value = !habbo.DisableForcedEffects;
        using var connection = _database.Connection();

        if (!UserCommandStore.SetForcedEffectsDisabled(connection, habbo.Id, value)) {
            throw new InvalidOperationException("User settings were not persisted.");
        }

        habbo.DisableForcedEffects = value;
        session.SendWhisper($"Forced FX mode is now {(value ? "disabled!" : "enabled!")}");
    }
}
