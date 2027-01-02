using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation.Sanctions;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Rooms.Chat.Commands.Moderator;

internal class UnmuteCommand : ITargetChatCommand
{
    private readonly IDatabase _database;
    private readonly IPlayerSanctionRecord? _sanctions;
    public string Key => "unmute";

    public string Parameters => "%username%";

    public string Description => "Unmute a currently muted user.";

    public bool MustBeInSameRoom => false;

    public UnmuteCommand(IDatabase database, IPlayerSanctionRecord? sanctions = null)
    {
        _database = database;
        _sanctions = sanctions;
    }

    public Task Execute(GameClient session, Room room, Habbo target, string[] parameters)
    {
        if (!session.GetHabbo().Access.Outranks(target.Access)) {
            return Task.CompletedTask;
        }

        using var connection = _database.Connection();
        ModerationCommandStore.Unmute(connection, target.Id);
        _sanctions?.End(target.Id, SanctionKind.Mute);
        target.TimeMuted = 0;
        target.Client?.SendNotification($"You have been un-muted by {session.GetHabbo().Username}!");
        session.SendWhisper($"You have successfully un-muted {target.Username}!");

        return Task.CompletedTask;
    }
}
