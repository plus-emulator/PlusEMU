using Plus.HabboHotel.Items.Wired.Modern.Actions;

namespace Plus.HabboHotel.Items.Wired.Configuration;

/// <summary>The group boxes. WiredEditorStoreRules puts their ints and text in the stored form first.</summary>
internal static partial class WiredNativeAuxiliaryEditor
{
    private static IEnumerable<KeyValuePair<string, Spec>> GroupMembership()
    {
        // [group id]; the users to invite, the triggering user by default.
        yield return new(WiredGroupActions.Invite, new(Sources([], [TargetUsers], [0]), n =>
            Shape(n, 1, 0, 1, 0) ? Roles(Draft(n, n.OwnedIntParams), [], [("users", n.UserSourceTypes[0])]) : null));
        // [group id, cancel a pending invitation 0/1].
        yield return new(WiredGroupActions.Remove, new(Sources([], [TargetUsers], [0, 0]), n =>
            Shape(n, 2, 0, 1, 0) ? Roles(Draft(n, n.OwnedIntParams), [], [("users", n.UserSourceTypes[0])]) : null));
        // [change (0 joins, 1 leaves)]; the text is the group id, or empty for the room's group.
        yield return new(WiredGroupActions.MembershipTrigger, new(Meta(0, 0, [WiredGroupActions.Joined]), n =>
            Shape(n, 1, 0, 0, 0) ? Draft(n, n.OwnedIntParams, n.Text) : null));
    }
}
