using System.Globalization;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Rooms;

namespace Plus.HabboHotel.Items.Wired.Modern.Actions;

/// <summary>Invite to group, Remove from group and the Group membership changed trigger.</summary>
public static class WiredGroupActions
{
    public const string Invite = "wf_act_invite_group";
    public const string Remove = "wf_act_remove_group";
    public const string MembershipTrigger = "wf_trg_group_membership";
    public const int Joined = 0;
    public const int Left = 1;
    public const string NotOwnedKey = "wiredfurni.error.group_not_owned";
    public const string OwnerOnlyKey = "wiredfurni.error.owner_only";

    public static readonly IReadOnlySet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Invite, Remove };

    /// <summary>Only the owner of a group effect reads and changes it.</summary>
    public static bool IsClosedTo(IWiredItem box, int userId) => box is IWiredConfiguredItem configured && Names.Contains(configured.Descriptor.CanonicalName)
        && box.Item.UserId != userId;

    private static int P(WiredConfiguration config, int index) => config.IntParams.Length > index ? config.IntParams[index] : 0;

    // [group id]; [group id, cancel invitation]. A box that was never saved has group 0 and does nothing.
    public static bool Execute(string name, WiredRuntimeContext context, WiredConfiguration config, RoomUser[] users)
    {
        var groupId = P(config, 0);

        if (groupId <= 0 || context.Room.GetWired().GroupMembership is not { } groups) {
            return false;
        }

        var targets = users.Where(user => !user.IsBot).ToArray();

        return context.Room.GetWired().AfterSay(() => Change(name, context.Room, groups, config, groupId, targets))
            || Change(name, context.Room, groups, config, groupId, targets);
    }

    private static bool Change(string name, Room room, IWiredGroupMembership groups, WiredConfiguration config, int groupId, RoomUser[] targets)
    {
        if (name.Equals(Invite, StringComparison.OrdinalIgnoreCase)) {
            return groups.Invite(groupId, targets, room);
        }

        var changed = false;

        foreach (var target in targets) {
            changed |= groups.Remove(groupId, target, P(config, 1) == 1);
        }

        return changed;
    }

    /// <summary>[change (0 joins, 1 leaves)]; the text is the group id, or empty for the room's group.</summary>
    public static bool MatchesMembership(WiredRuntimeContext context, WiredConfiguration config)
    {
        var group = config.Text.Length > 0 ? config.Text : context.Room.Group?.Id.ToString(CultureInfo.InvariantCulture);

        return context.Event.Code.ToString(CultureInfo.InvariantCulture) == group && context.Event.Action == P(config, 0);
    }
}
