using Microsoft.Extensions.Logging;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Navigator;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.Communication.Packets.Outgoing.Rooms.Session;
using Plus.Communication.Packets.Outgoing.Users;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.HabboHotel.Users.Newcomers;
using Plus.HabboHotel.Users.UserData;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users;

[Singleton]
public interface IUserNameService
{
    Task Check(GameClient session, string name);
    Task Change(GameClient session, string name);
}

public sealed class UserNameService(
    IUserDataFactory users,
    IWordFilterManager wordFilter,
    IGameClientManager clients,
    IRoomManager rooms,
    IAchievementManager achievements,
    INameChangeStore store,
    TimeProvider clock,
    ILogger<UserNameService> logger,
    INewcomerService? newcomers = null) : IUserNameService
{
    private const string AllowedCharacters = "abcdefghijklmnopqrstuvwxyz.,_-;:?!1234567890";

    public async Task Check(GameClient session, string name)
    {
        if (name.Length > 15) {
            session.Send(new NameChangeUpdateComposer(name, NameChangeError.TooLong));

            return;
        }

        if (name.Length < 3) {
            session.Send(new NameChangeUpdateComposer(name, NameChangeError.TooShort));

            return;
        }

        var habbo = session.GetHabbo();
        var inUse = await users.HabboExists(name);
        var lowerName = name.ToLower();

        if (lowerName.Any(character => !AllowedCharacters.Contains(character)) ||
            wordFilter.IsFiltered(name) || HasReservedCheckPrefix(habbo, lowerName)) {
            session.Send(new NameChangeUpdateComposer(name, NameChangeError.InvalidName));

            return;
        }

        if (inUse) {
            session.Send(new NameChangeUpdateComposer(name, NameChangeError.InUse, ["100", "101", "102"]));

            return;
        }

        session.Send(new NameChangeUpdateComposer(name, NameChangeError.None));
    }

    public async Task Change(GameClient session, string newName)
    {
        var habbo = session.GetHabbo();
        var isNewcomer = habbo.NewcomerSteps.HasFlag(NewcomerSteps.Style);
        var room = habbo.CurrentRoom;
        var roomUser = room?.GetRoomUserManager().GetRoomUserByHabbo(habbo.Username);

        if (roomUser == null && !isNewcomer) {
            return;
        }

        var oldName = habbo.Username;
        var changedAt = clock.GetUtcNow();

        if (newName == oldName) {
            if (!Persist(habbo.Id, oldName, newName, changedAt, false)) {
                return;
            }

            habbo.LastNameChangedAt = changedAt;
            FinishStyle(habbo, isNewcomer);
            session.Send(new UpdateUsernameComposer(newName));

            return;
        }

        if (!isNewcomer && !NameChangePolicy.CanChange(habbo, changedAt)) {
            session.SendNotification("Oops, it appears you currently cannot change your username!");

            return;
        }

        if (await Refuse(habbo, newName) is { } error) {
            session.Send(new UpdateUsernameComposer(newName, error));

            return;
        }

        if (!ReferenceEquals(habbo.CurrentRoom, room) ||
            room?.GetRoomUserManager().GetRoomUserByHabbo(oldName) != roomUser) {
            return;
        }

        var persistenceAttempted = false;

        if (!clients.TryChangeClientUsername(session, oldName, newName, () =>
            {
                persistenceAttempted = true;

                return Persist(habbo.Id, oldName, newName, changedAt, true);
            })) {
            if (!persistenceAttempted) {
                session.SendNotification("Oops! An issue occoured whilst updating your username.");
            }

            return;
        }

        habbo.ChangingName = false;
        FinishStyle(habbo, isNewcomer);
        room?.GetRoomUserManager().RemoveUserFromRoom(session, true);
        habbo.Username = newName;
        habbo.ProfileChanged();
        habbo.LastNameChangedAt = changedAt;
        habbo.Messenger?.NotifyChangesToFriends();
        session.Send(new UpdateUsernameComposer(newName));

        if (room != null && roomUser != null) {
            room.SendPacket(new UserNameChangeComposer(room.Id, roomUser.VirtualId, newName));
        }

        foreach (var ownedRoom in rooms.GetRooms().ToList()) {
            if (ownedRoom == null || ownedRoom.OwnerId != habbo.Id || ownedRoom.OwnerName == newName) {
                continue;
            }

            ownedRoom.OwnerName = newName;
            ownedRoom.SendPacket(new RoomInfoUpdatedComposer(ownedRoom.Id));
        }

        achievements.ProgressAchievement(session, "ACH_Name", 1);

        if (room != null) {
            session.Send(new RoomForwardComposer(room.Id));
        }
    }

    private async Task<NameChangeError?> Refuse(Habbo habbo, string name)
    {
        var lowerName = name.ToLower();

        return name.Length < 3 ? NameChangeError.TooShort
            : name.Length > 15 ? NameChangeError.TooLong
            : lowerName.Any(character => !AllowedCharacters.Contains(character)) || HasReservedChangePrefix(habbo, lowerName) || wordFilter.IsFiltered(name) ? NameChangeError.InvalidName
            : await users.HabboExists(name) ? NameChangeError.InUse
            : null;
    }

    private void FinishStyle(Habbo habbo, bool isNewcomer)
    {
        if (isNewcomer) {
            newcomers?.FinishStyle(habbo);
        }
    }

    private bool Persist(int userId, string oldName, string newName, DateTimeOffset changedAt, bool writeLog)
    {
        try {
            return store.Change(userId, oldName, newName, changedAt, writeLog);
        }
        catch (Exception exception) {
            logger.LogError(exception, "Failed to persist username change for user {UserId}", userId);

            return false;
        }
    }

    private static bool HasReservedCheckPrefix(Habbo habbo, string lowerName) =>
        !habbo.Access.Can(PermissionKeys.ModerationTool) && lowerName.Contains("mod") ||
        lowerName.Contains("adm") || lowerName.Contains("admin") || lowerName.Contains("m0d") ||
        !lowerName.Contains("mod") && habbo.Access.Can(PermissionKeys.AvatarNameStaffPrefixRequired);

    private static bool HasReservedChangePrefix(Habbo habbo, string lowerName) =>
        !habbo.Access.Can(PermissionKeys.ModerationTool) && lowerName.Contains("mod") ||
        lowerName.Contains("adm") || lowerName.Contains("admin") || lowerName.Contains("m0d") ||
        lowerName.Contains("mob") || lowerName.Contains("m0b") ||
        !lowerName.Contains("mod") && habbo.Access.Can(PermissionKeys.AvatarNameStaffPrefixRequired);
}
