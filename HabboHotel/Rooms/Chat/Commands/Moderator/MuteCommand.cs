using Plus.HabboHotel.Permissions;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation.Sanctions;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Rooms.Chat.Commands.Moderator;

internal class MuteCommand : ITargetChatCommand
{
    // A sanction counts in hours. A shorter mute only makes a room quiet.
    private const int ShortestSanctionSeconds = 3600;

    private readonly IDatabase _database;
    private readonly IPlayerSanctionRecord? _sanctions;
    public string Key => "mute";

    public string Parameters => "%username% %time%";

    public string Description => "Mute another user for a certain amount of time.";

    public bool MustBeInSameRoom => false;

    public MuteCommand(IDatabase database, IPlayerSanctionRecord? sanctions = null)
    {
        _database = database;
        _sanctions = sanctions;
    }

    public Task Execute(GameClient session, Room room, Habbo target, string[] parameters)
    {
        if (!session.GetHabbo().Access.Outranks(target.Access)) {
            session.SendWhisper("Oops, you cannot mute that user.");

            return Task.CompletedTask;
        }

        if (parameters.Length > 0 && double.TryParse(parameters[0], out var time) && double.IsFinite(time) && time > 0) {
            if (time > 600 && !session.GetHabbo().Access.Can(PermissionKeys.ModerationMuteLimitOverride)) {
                time = 600;
            }

            time = Math.Min(time, int.MaxValue);

            using var connection = _database.Connection();
            ModerationCommandStore.Mute(connection, target.Id, time);

            if (time >= ShortestSanctionSeconds) {
                _sanctions?.Add(target.Id, SanctionStep.Mute(TimeSpan.FromSeconds(time)), "", session.GetHabbo().Username);
            }

            if (target.Client != null) {
                target.TimeMuted = time;
                target.Client.SendNotification($"You have been muted by a moderator for {time} seconds!");
            }

            session.SendWhisper($"You have successfully muted {target.Username} for {time} seconds.");
        }
        else {
            session.SendWhisper("Please enter a valid integer.");
        }

        return Task.CompletedTask;
    }
}
