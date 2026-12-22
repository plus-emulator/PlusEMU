using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Subscriptions;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Groups;

/// <summary>How many groups a user may be a member of, and whether that is the limit of a club member.</summary>
public readonly record struct GroupMembershipLimit(int Groups, bool Club);

[Singleton]
public interface IGroupLimits
{
    GroupMembershipLimit For(int userId);
}

public sealed class GroupLimits(IGameClientManager clients, IAccessControl permissions, ISettingsManager settings) : IGroupLimits
{
    public GroupMembershipLimit For(int userId)
    {
        var access = clients.GetClientByUserId(userId)?.GetHabbo().Access ?? permissions.Resolve(userId);

        return new(ClubLimits.For(access, "groups", settings), ClubAccess.LevelFor(access) > 0);
    }
}
