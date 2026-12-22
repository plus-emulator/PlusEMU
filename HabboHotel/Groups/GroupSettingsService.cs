using System.Collections.Immutable;
using Plus.Communication.Packets.Outgoing.Groups;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Groups;

/// <param name="AllowPrivateInvitations">Null when the client does not send it: the saved value stays.</param>
public readonly record struct GroupSettingsRequest(int GroupId, int Type, int FurniOptions, bool? AllowPrivateInvitations = null);

[Singleton]
public interface IGroupSettingsService
{
    Task Update(GameClient session, GroupSettingsRequest request);
}

public sealed class GroupSettingsService(
    IGroupManager groups,
    IRoomManager rooms,
    IGroupSettingsStore store,
    IGameClientManager clients) : IGroupSettingsService
{
    public Task Update(GameClient session, GroupSettingsRequest request)
    {
        if (!groups.TryGetGroup(request.GroupId, out var group)) {
            return Task.CompletedTask;
        }

        lock (group) {
            if (!groups.TryGetGroup(group.Id, out var current) || !ReferenceEquals(current, group) ||
                group.CreatorId != session.GetHabbo().Id) {
                return Task.CompletedTask;
            }

            var type = request.Type switch
            {
                1 => GroupType.Locked,
                2 => GroupType.Private,
                _ => GroupType.Open
            };
            var requests = type == GroupType.Locked
                ? ImmutableArray<int>.Empty
                : group.GetRequests.ToImmutableArray();

            var allowPrivateInvitations = request.AllowPrivateInvitations ?? group.AllowPrivateInvitations;

            if (!store.Update(group.Id, type, request.FurniOptions == 1, allowPrivateInvitations, requests)) {
                return Task.CompletedTask;
            }

            var ownerOnlyInvitations = group.OwnerOnlyInvitations;
            group.Type = type;
            group.AllowPrivateInvitations = allowPrivateInvitations;

            foreach (var userId in requests) {
                group.HandleRequest(userId, false);
            }

            group.AdminOnlyDeco = request.FurniOptions;

            if (group.OwnerOnlyInvitations != ownerOnlyInvitations) {
                foreach (var admin in group.GetAdministrators.Append(group.CreatorId).Distinct()) {
                    clients.GetClientByUserId(admin)?.Send(new GroupDetailsChangedComposer(group.Id));
                }
            }

            PublishRoomRights(group);

            return Task.CompletedTask;
        }
    }

    private void PublishRoomRights(Group group)
    {
        if (!rooms.TryGetRoom(group.RoomId, out var room)) {
            return;
        }

        foreach (var user in room.GetRoomUserManager().GetRoomUsers().ToList()) {
            if (user.GetClient() is { } client) {
                room.GetRoomUserManager().RefreshControllerRights(client);
            }
        }
    }
}
