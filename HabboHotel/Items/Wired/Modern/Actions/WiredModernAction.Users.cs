using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Games.Teams;

namespace Plus.HabboHotel.Items.Wired.Modern.Actions;

public sealed partial class WiredModernAction
{
    private bool ChangeTeam(string name, WiredRuntimeContext context, WiredConfiguration config)
    {
        var changed = false;
        context.Room.GetGameManager().Highscores.Invalidate();

        foreach (var user in Users(context, config, "users")) {
            changed |= name == "wf_act_join_team"
                ? WiredActionVerbs.JoinTeam(context, user, Param(config, 0), (Team)Param(config, 1), Param(config, 3))
                : WiredActionVerbs.LeaveTeam(context, user);
        }

        return changed;
    }

    private bool GiveScore(string name, WiredRuntimeContext context, WiredConfiguration config)
    {
        var changed = false;
        var amount = Param(config, 0) * (Param(config, 1) == 1 ? -1 : 1);

        if (name == "wf_act_give_score_tm" && config.IntParams.Length == 5) {
            foreach (var user in Users(context, config, "users").Where(user => !user.IsBot)) {
                changed |= WiredGameState.For(context.Room).GiveScore(context.Room, Item.Id, user.HabboId,
                    (Team)Param(config, 2), amount, config.ScoreQuotaPerGame, score => _publish(score with { Actor = user }));
            }

            return changed;
        }

        if (name == "wf_act_give_score_tm") {
            var playerId = context.Event.Actor is { IsBot: false } actor ? actor.HabboId : 0;

            if (config.ScoreQuotaPerGame.HasValue && playerId == 0) {
                return false;
            }

            return WiredGameState.For(context.Room).GiveScore(context.Room, Item.Id, playerId, (Team)Param(config, 2), amount, config.ScoreQuotaPerGame, _publish);
        }

        foreach (var user in Users(context, config, "users").Where(user => !user.IsBot)) {
            changed |= WiredGameState.For(context.Room).GiveScore(context.Room, Item.Id, user.HabboId, user.Team, amount, config.ScoreQuotaPerGame,
                score => _publish(score with { Actor = user }));
        }

        return changed;
    }

    private bool ModerateUsers(string name, WiredRuntimeContext context, WiredConfiguration config)
    {
        var changed = false;
        DateTimeOffset mutedUntil = default;
        var now = name == "wf_act_mute_triggerer" ? _clock.GetUtcNow() : default;

        if (name == "wf_act_mute_triggerer" && !RoomMuteDeadline.TryCreate(now, Param(config, 0), out mutedUntil)) {
            return false;
        }

        foreach (var user in Users(context, config, "users").Where(user => !user.IsBot)) {
            var client = user.GetClient();
            var player = client?.GetHabbo();

            if (player == null || client == null) {
                continue;
            }

            if (player.Id == context.Room.OwnerId) {
                // The owner is not kicked and is whispered this notification.
                if (name == "wf_act_kick_user") {
                    client.Send(new WiredChatComposer(user.VirtualId, user.VirtualId, KickOwnerException, 34, -1, true));
                }

                continue;
            }

            if (player.Access.Can(PermissionKeys.ModerationTool)) {
                continue;
            }

            // Kick User whispers the user even when the box has no message (an empty line).
            if (name == "wf_act_kick_user" || config.Text.Length > 0) {
                client.Send(new WiredChatComposer(user.VirtualId, user.VirtualId, FormatLegacyText(context, user, config.Text), 34, -1, true));
            }

            if (name == "wf_act_kick_user") {
                Kick(context, user, client);
            }
            else {
                context.Room.MutedUsers[player.Id] = mutedUntil;
            }

            changed = true;
        }

        return changed;
    }

    // The kick applies avatar effect 4 on the next 500 ms state update and removes the user 2000 ms after the firing.
    // The removal sends no GenericError and closes with the short 2.
    private void Kick(WiredRuntimeContext context, RoomUser user, GameClient client)
    {
        var room = context.Room;
        var wired = room.GetWired();

        void Glow()
        {
            user.SetWiredEffect(0);
            user.ApplyEffect(KickEffectId);
        }

        void Remove()
        {
            if (user.IsAttachedTo(room)) {
                room.GetRoomUserManager().RemoveUserFromRoom(client, true, closeReason: KickCloseReason);
            }
        }

        if (!wired.ScheduleAux(context, KickRemoveMilliseconds, Remove)) {
            Remove();

            return;
        }

        if (!wired.ScheduleAux(context, 0, () =>
            {
                if (user.IsAttachedTo(room)) {
                    Glow();
                }
            }, alignToStateUpdate: true)) {
            Glow();
        }
    }

    private const int KickEffectId = 4;
    private const int KickRemoveMilliseconds = 2000;
    private const short KickCloseReason = 2;
}
