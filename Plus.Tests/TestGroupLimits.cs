using Plus.HabboHotel.Groups;

namespace Plus.Tests;

/// <summary>The limit of every user in the test: 50 groups without club, unless the test sets another.</summary>
internal sealed class TestGroupLimits : IGroupLimits
{
    public GroupMembershipLimit Limit { get; set; } = new(50, false);

    public GroupMembershipLimit For(int userId) => Limit;
}
