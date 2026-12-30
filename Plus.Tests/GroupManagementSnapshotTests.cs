using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using Plus.Communication.Packets.Outgoing.Groups;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

public sealed class GroupManagementSnapshotTests
{
    [Theory]
    [InlineData("b0101s02023", 1, 1, 0, 2, 2, 3)]
    [InlineData("b01010t04044", 1, 1, 0, 104, 4, 4)]
    [InlineData("b123451", 123, 45, 1, 0, 0, 0)]
    public void BadgeParserProducesFiveBoundedTriplets(string badge, int symbol1, int colour1, int position1, int symbol2, int colour2, int position2)
    {
        Assert.True(GroupManagementSnapshotService.TryParseBadge(badge, out var pieces));
        Assert.Equal(5, pieces.Length);
        Assert.Equal(new GroupBadgePiece(symbol1, colour1, position1), pieces[0]);
        Assert.Equal(new GroupBadgePiece(symbol2, colour2, position2), pieces[1]);
    }

    [Theory]
    [InlineData("b1")]
    [InlineData("b010101s020202s030303s040404s050505s060606")]
    [InlineData("b01xx")]
    public void MalformedBadgeIsRejected(string badge) =>
        Assert.False(GroupManagementSnapshotService.TryParseBadge(badge, out _));

    [Theory]
    [InlineData("b+101")]
    [InlineData("b-101")]
    [InlineData("b０１０１")]
    public void BadgeParserRejectsNonAsciiAndSignedDigits(string badge) =>
        Assert.False(GroupManagementSnapshotService.TryParseBadge(badge, out _));

    [Fact]
    public void ComposerRecomposesFromImmutableNoRoomSnapshot()
    {
        var pieces = ImmutableArray.Create(new GroupBadgePiece(1, 2, 3), default, default, default, default);
        var snapshot = new GroupManagementSnapshot(false, 0, string.Empty, 7, "group", "description", 4, 5, 2, 1, pieces, "b01023", 6, true);
        var composer = new ManageGroupComposer(snapshot);
        var (client, sent) = HabbiconTestSupport.Client(new Habbo());

        client.Send(composer);
        client.Send(composer);

        Assert.Equal(2, sent.Count);
        Assert.Equal(sent[0].Payload, sent[1].Payload);
    }

    [Fact]
    public void RoomSnapshotRetainsMissingRoomNameAndLockedType()
    {
        var snapshot = new GroupManagementSnapshot(true, 9, string.Empty, 7, "group", "description", 4, 5, 1, 0,
            ImmutableArray.Create(default(GroupBadgePiece), default, default, default, default), "", 0, false);
        Assert.True(snapshot.HasRoom);
        Assert.Equal(string.Empty, snapshot.RoomName);
        Assert.Equal(1, snapshot.Type);
    }

    [Fact]
    public void ServiceAllowsCreatorAndOverrideButDeniesUnprivilegedUser()
    {
        var group = GroupFixture(creatorId: 1);
        var service = new GroupManagementSnapshotService(GroupManager(group), new MissingRoomLoader());
        var (creator, creatorSent) = HabbiconTestSupport.Client(new Habbo { Id = 1 });
        var overrideRole = new AccessRole(1, "group-admin", "Group admin", 1, 1, "", true, [PermissionKeys.GroupManagementOverride], new Dictionary<string, int>());
        var (administrator, administratorSent) = HabbiconTestSupport.Client(new Habbo { Id = 2, Access = UserAccess.Create([new RoleAssignment(overrideRole)]) });
        var (denied, deniedSent) = HabbiconTestSupport.Client(new Habbo { Id = 3 });

        service.Send(creator, group.Id);
        service.Send(administrator, group.Id);
        service.Send(denied, group.Id);

        Assert.Single(creatorSent);
        Assert.Single(administratorSent);
        Assert.Empty(deniedSent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheManagementPacketEndsWithTheInvitationSetting(bool allowed)
    {
        var group = GroupFixture(creatorId: 1);
        group.AllowPrivateInvitations = allowed;
        var (creator, sent) = HabbiconTestSupport.Client(new Habbo { Id = 1 });

        new GroupManagementSnapshotService(GroupManager(group), new MissingRoomLoader()).Send(creator, group.Id);

        Assert.Equal(allowed ? 1 : 0, Assert.Single(sent).Payload[^1]);
    }

    [Fact]
    public void ManagedBadgePartsAreSentWithEditorIds()
    {
        var group = GroupFixture(creatorId: 1);
        group.Badge = "b21020t04030s68041";
        var service = new GroupManagementSnapshotService(GroupManager(group), new MissingRoomLoader());
        var (creator, sent) = HabbiconTestSupport.Client(new Habbo { Id = 1 });

        service.Send(creator, group.Id);

        var parts = HabbiconTestSupport.Incoming(5, 65, 2, 0, 122, 3, 0, 173, 4, 1, 0, 0, 0, 0, 0, 0, "b21020t04030s68041").Buffer.ToArray();
        Assert.Contains(Convert.ToHexString(parts), Convert.ToHexString(Assert.Single(sent).Payload));
    }

    private static Group GroupFixture(int creatorId)
    {
        var group = (Group)RuntimeHelpers.GetUninitializedObject(typeof(Group));
        group.Id = 7;
        group.CreatorId = creatorId;
        group.Name = "group";
        group.Description = "description";
        group.Badge = "b0101";
        group.RoomId = 0;
        group.Colour1 = 1;
        group.Colour2 = 2;
        group.Type = GroupType.Open;

        foreach (var field in new[] { "_members", "_administrators", "_requests" }) {
            typeof(Group).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(group, new List<int>());
        }

        return group;
    }

    private static IGroupManager GroupManager(Group group)
    {
        var proxy = DispatchProxy.Create<IGroupManager, GroupManagerProxy>();
        ((GroupManagerProxy)(object)proxy).Group = group;

        return proxy;
    }

    public class GroupManagerProxy : DispatchProxy
    {
        public Group Group { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name == "get_BadgePartIds") {
                return GroupBadgeTestIds.Habbo;
            }

            if (method?.Name != nameof(IGroupManager.TryGetGroup)) {
                throw new NotSupportedException(method?.Name);
            }

            args![1] = Group;

            return (int)args[0]! == Group.Id;
        }
    }

    private sealed class MissingRoomLoader : IRoomDataLoader
    {
        public bool TryGetData(uint roomId, [NotNullWhen(true)] out RoomData? data)
        {
            data = null;

            return false;
        }
        public List<RoomData> GetRoomsDataByOwnerSortByName(int ownerId) => [];
    }
}
