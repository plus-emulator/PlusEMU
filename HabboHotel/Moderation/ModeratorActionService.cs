using System.Globalization;
using Dapper;
using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.Communication.Packets.Outgoing.Navigator;
using Plus.Communication.Packets.Outgoing.Rooms.Settings;
using Plus.Core.Language;
using Plus.Core.Settings;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation.Sanctions;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Plus.Utilities;

namespace Plus.HabboHotel.Moderation;

public sealed record ModerateRoomRequest(uint RoomId, bool Lock, bool Rename, bool KickAll);

public interface IModeratorActionStore
{
    void AddCaution(int userId);
    void SetMute(int userId, long seconds);
    void ModerateRoom(uint roomId, bool rename, bool locked, bool endPromotion);
}

public sealed class ModeratorActionStore(IDatabase database) : IModeratorActionStore
{
    public void AddCaution(int userId)
    {
        using var connection = database.Connection();
        connection.Execute("UPDATE user_info SET cautions = cautions + 1 WHERE user_id = @userId LIMIT 1", new { userId });
    }

    public void SetMute(int userId, long seconds)
    {
        using var connection = database.Connection();
        connection.Execute("UPDATE users SET time_muted = @seconds WHERE id = @userId LIMIT 1", new { seconds, userId });
    }

    public void ModerateRoom(uint roomId, bool rename, bool locked, bool endPromotion)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        connection.Execute("""
            UPDATE rooms SET caption = CASE WHEN @rename THEN @caption ELSE caption END,
                description = CASE WHEN @rename THEN @caption ELSE description END,
                state = CASE WHEN @locked THEN 'locked' ELSE state END, tags = ''
            WHERE id = @roomId LIMIT 1
            """, new { roomId, rename, locked, caption = ModeratorActionService.InappropriateRoomText }, transaction);

        if (endPromotion) {
            connection.Execute("DELETE FROM room_promotions WHERE room_id = @roomId", new { roomId }, transaction);
        }

        transaction.Commit();
    }
}

public interface IModeratorActionService
{
    void Caution(GameClient actor, int targetId, string message);
    void Message(GameClient actor, int targetId, string message);
    void Mute(GameClient actor, int targetId, int minutes, string reason = "");
    void Kick(GameClient actor, int targetId);

    /// <summary>Takes a player out of the room without a moderator, with the reason as an alert when there is one. False when the player is not in a room.</summary>
    bool Kick(int targetId, string reason);

    /// <summary>Mutes a player without a moderator, online or offline.</summary>
    void Mute(int targetId, long seconds);
    void ModerateRoom(GameClient actor, ModerateRoomRequest request);
}

public sealed class ModeratorActionService(IGameClientManager clients, IModeratorUserLookup users, IRoomManager rooms,
    IAccessControl access, ILanguageManager language, IModeratorActionStore store, IPlayerSanctionRecord? sanctions = null,
    ISettingsManager? settings = null) : IModeratorActionService
{
    internal const string InappropriateRoomText = "Inappropriate to Hotel Management";

    public void Caution(GameClient actor, int targetId, string message)
    {
        if (!MayAct(actor, targetId)) {
            return;
        }

        var text = StringCharFilter.WithoutMarkup(message);
        store.AddCaution(targetId);
        sanctions?.Add(targetId, SanctionStep.Alert, text, actor.GetHabbo().Username);
        clients.GetClientByUserId(targetId)?.Send(new ModeratorCautionComposer(text, InfoUrl));
    }

    public void Message(GameClient actor, int targetId, string message)
    {
        if (MayAct(actor, targetId)) {
            clients.GetClientByUserId(targetId)?.Send(new ModeratorMessageComposer(StringCharFilter.WithoutMarkup(message), InfoUrl));
        }
    }

    private string InfoUrl => settings?.TryGetValue("moderation.info_url", "") ?? "";

    private bool MayAct(GameClient actor, int targetId)
    {
        var online = users.GetById(targetId);

        return (online != null || users.GetUsername(targetId) != null) && MayAct(actor, targetId, online);
    }

    private bool MayAct(GameClient actor, int targetId, Habbo? online) => online != null
        ? actor.GetHabbo().Access.Outranks(online.Access)
        : access.Outranks(actor.GetHabbo().Id, targetId);

    public void Mute(GameClient actor, int targetId, int minutes, string reason = "")
    {
        if (minutes < 0) {
            return;
        }

        var online = users.GetById(targetId);

        if (online == null && users.GetUsername(targetId) == null) {
            actor.SendWhisper("An error occoured whilst finding that user in the database.");

            return;
        }

        if (!MayAct(actor, targetId, online)) {
            actor.SendWhisper("Oops, you cannot mute that user.");

            return;
        }

        var seconds = (long)minutes * 60;
        var text = StringCharFilter.WithoutMarkup(reason);
        Mute(targetId, online, seconds);

        if (minutes > 0) {
            sanctions?.Add(targetId, SanctionStep.Mute(TimeSpan.FromMinutes(minutes)), text, actor.GetHabbo().Username);
        }

        online?.Client?.SendNotification($"You have been muted by a moderator for {seconds.ToString(CultureInfo.InvariantCulture)} seconds!"
            + (text.Length > 0 ? $"\r\r{text}" : ""));
    }

    public void Kick(GameClient actor, int targetId)
    {
        var target = clients.GetClientByUserId(targetId);
        var habbo = target?.GetHabbo();
        var room = habbo?.CurrentRoom;

        if (habbo == null || room == null || habbo.Id == actor.GetHabbo().Id) {
            return;
        }

        if (!actor.GetHabbo().Access.Outranks(habbo.Access)) {
            actor.SendNotification(language.TryGetValue("moderation.kick.disallowed"));

            return;
        }

        room.GetRoomUserManager().RemoveUserFromRoom(target!, true);
    }

    public bool Kick(int targetId, string reason)
    {
        var target = clients.GetClientByUserId(targetId);

        if (target?.GetHabbo() is not { CurrentRoom: { } room } habbo || room.GetRoomUserManager().GetRoomUserByHabbo(habbo.Id) == null) {
            return false;
        }

        if (reason.Length > 0) {
            target.SendNotification(reason);
        }

        room.GetRoomUserManager().RemoveUserFromRoom(target, true);

        return true;
    }

    public void Mute(int targetId, long seconds) => Mute(targetId, users.GetById(targetId), seconds);

    // The row goes first. The logout save writes an online player's own value under WalletSync, so it changes under that lock.
    // After the logout save the session is gone for this, and only the row counts.
    private void Mute(int targetId, Habbo? online, long seconds)
    {
        if (online == null) {
            store.SetMute(targetId, seconds);

            return;
        }

        lock (online.WalletSync) {
            store.SetMute(targetId, seconds);

            if (!online.WalletClosed) {
                online.TimeMuted = seconds;
            }
        }
    }

    public void ModerateRoom(GameClient actor, ModerateRoomRequest request)
    {
        if (!rooms.TryGetRoom(request.RoomId, out var room)) {
            return;
        }

        var habbo = actor.GetHabbo();

        if (room.OwnerId != habbo.Id && !access.Outranks(habbo.Id, room.OwnerId)) {
            return;
        }

        store.ModerateRoom(room.Id, request.Rename, request.Lock, room.HasActivePromotion);

        if (request.Rename) {
            room.Name = InappropriateRoomText;
            room.Description = InappropriateRoomText;
        }

        if (request.Lock) {
            room.Access = RoomAccess.Doorbell;
        }

        room.ClearTags();
        room.EndPromotion();
        room.SendPacket(new RoomSettingsSavedComposer(room.Id));
        room.SendPacket(new RoomInfoUpdatedComposer(room.Id));

        if (!request.KickAll) {
            return;
        }

        foreach (var user in room.GetRoomUserManager().GetUserList().ToList()) {
            if (user == null || user.IsBot) {
                continue;
            }

            var client = user.GetClient();
            var target = client?.GetHabbo();

            if (target == null || target.Id == habbo.Id || !habbo.Access.Outranks(target.Access)) {
                continue;
            }

            room.GetRoomUserManager().RemoveUserFromRoom(client!, true);
        }
    }
}
