using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Grants;

namespace Plus.HabboHotel.Rooms.Chat.Commands.Moderator;

internal class GiveCommand(IUserMaintenanceService maintenance) : ITargetChatCommand
{
    public string Key => "give";

    public string Parameters => "%username% %type% %amount%";

    public string Description => "";

    public bool MustBeInSameRoom => false;

    public async Task Execute(GameClient session, Room room, Habbo target, string[] parameters)
    {
        var actor = session.GetHabbo();

        if (target.Id != actor.Id && !actor.Access.Outranks(target.Access)) {
            return;
        }

        if (parameters.Length == 0) {
            session.SendWhisper("Please enter a currency type! (coins, duckets, diamonds, gotw or an activity point type number)");

            return;
        }

        var (currency, label, confirmation) = parameters[0].ToLowerInvariant() switch
        {
            "coins" or "credits" => (UserCurrency.Credits, "Credit(s)", null),
            "pixels" or "duckets" => (UserCurrency.Duckets, "Ducket(s)", null),
            "diamonds" => (UserCurrency.Diamonds, "Diamond(s)", null),
            "gotw" or "gotwpoints" => (UserCurrency.Gotw, "GOTW Point(s)", "GOTW point(s)"),
            var key when int.TryParse(key, out var type) && ActivityPointType.IsValid(type) =>
                (UserCurrency.From(type), $"activity point(s) of type {type}", null),
            _ => ((UserCurrency?)null, "", (string?)null)
        };

        if (currency is not { } value) {
            session.SendWhisper($"'{parameters[0]}' is not a valid currency!");

            return;
        }

        var right = value.IsCredits ? PermissionKeys.CommandGiveCoins : value.Type switch
        {
            ActivityPointType.Duckets => PermissionKeys.CommandGivePixels,
            ActivityPointType.Gotw => PermissionKeys.CommandGiveGotw,
            _ => PermissionKeys.CommandGiveDiamonds
        };

        if (!actor.Access.Can(right)) {
            session.SendWhisper("Oops, it appears that you do not have the permissions to use this command!");

            return;
        }

        if (!int.TryParse(parameters.ElementAtOrDefault(1), out var amount) || amount <= 0) {
            session.SendWhisper("Oops, that appears to be an invalid amount!");

            return;
        }

        var outcome = await maintenance.GiveCurrency(target, value, amount);

        if (outcome.Code == GrantOutcome.BalanceOverflow) {
            session.SendWhisper("Oops, that amount would go over the maximum balance!");
        }

        if (!outcome.Succeeded) {
            return;
        }

        if (target.Id != actor.Id) {
            target.Client?.SendNotification($"{actor.Username} has given you {amount} {label}!");
        }

        session.SendWhisper($"Successfully given {amount} {confirmation ?? label} to {target.Username}!");
    }
}
