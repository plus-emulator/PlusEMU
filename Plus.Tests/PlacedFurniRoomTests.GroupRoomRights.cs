using Plus.Communication.Flash;
using Plus.Communication.Packets.Outgoing;
using Plus.Core.Settings;
using Plus.HabboHotel.Cache;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Xunit;

namespace Plus.Tests;

// The owner of a group home room can give rights to any avatar below controller level 1, so a group room keeps individual rights holders at level 1.
// A member who may decorate only through the group setting is level 2, the guild member level.
public partial class PlacedFurniRoomTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void BasicMembersBuildOnlyWhenGroupSettingsAllowIt(int adminsOnly, bool allowed)
    {
        var group = GroupWithAdmins();
        group.PublishJoin(8);
        group.AdminOnlyDeco = adminsOnly;
        _room.UsersWithRights = [];
        _room.Group = group;
        var member = new TestClient();
        var actor = Admit(member, 8, "member");
        Assert.Equal(allowed, _room.CheckRights(member, false, true));
        Assert.False(_room.CheckRights(member, true, true));

        if (allowed) {
            Assert.Equal("/flatctrl 2//", Assert.Single(RoomUserStatusSnapshot.Capture([actor])).Status);
            Assert.Equal(2, ControllerLevelSentTo(member));
        }
        else {
            Assert.False(actor.HasStatus("flatctrl"));
            Assert.DoesNotContain(member.Packets, packet => packet.Header == ServerPacketHeader.YouAreControllerComposer);
        }
    }

    [Theory]
    [InlineData("nobody", false, null, false)]
    [InlineData("rights", false, 1, false)]
    [InlineData("member", false, null, false)]
    [InlineData("member", true, 2, false)]
    [InlineData("admin", false, 3, true)]
    [InlineData("owner", false, 4, true)]
    public void RoomEntryAndARefreshFollowOneRule(string role, bool membersDecorate, int? level, bool raidProtection)
    {
        var group = GroupWithAdmins(role == "admin" ? [8] : []);
        group.AdminOnlyDeco = membersDecorate ? 0 : 1;
        _room.Group = group;
        _room.UsersWithRights = role == "rights" ? [8] : [];

        if (role == "member") {
            group.PublishJoin(8);
        }

        var client = role == "owner" ? _client : new TestClient();
        Admit(client, role == "owner" ? 7 : 8, role == "owner" ? null : "guest");
        var manager = _room.GetRoomUserManager();
        manager.SendRaidProtection(client);

        Assert.Equal(level is { } sent ? [(uint)sent] : [], client.Packets.Where(IsControllerPacket).Select(ControllerLevel));
        Assert.Equal(raidProtection, RaidProtection(client));

        client.Packets.Clear();
        manager.RefreshControllerRights(client);

        Assert.DoesNotContain(client.Packets, IsControllerPacket);
        Assert.Equal(raidProtection, RaidProtection(client));
    }

    [Theory]
    [InlineData(false, 1, 0)]
    [InlineData(true, null, null)]
    public void GivingAndTakingRoomRightsSendsOnlyAChangedLevel(bool admin, int? given, int? taken)
    {
        _room.Group = GroupWithAdmins(admin ? [8] : []);
        _room.UsersWithRights = [];
        var client = new TestClient();
        Admit(client, 8, "guest");
        var rights = new RoomRightsService(Proxy<IRoomRightsStore>((_, _) => null), null!, Proxy<ICacheManager>((_, _) => null));

        foreach (var (level, change) in new (int?, Action)[] { (given, () => rights.Assign(_room, _client, 8)), (taken, () => rights.Remove(_room, _client, [8])) }) {
            client.Packets.Clear();
            change();

            Assert.Equal(level is { } sent ? [(uint)sent] : [], client.Packets.Where(IsControllerPacket).Select(ControllerLevel));
            Assert.Equal([ServerPacketHeader.WiredPermissionsComposer, ServerPacketHeader.RaidProtectionCapabilityComposer],
                client.Packets.Where(packet => !IsControllerPacket(packet)).Select(packet => packet.Header));
            Assert.Equal(admin, RaidProtection(client));
        }
    }

    [Fact]
    public async Task ANewGroupTakesTheRoomRightsAwayInTheLoadedRoom()
    {
        _client.GetHabbo().Access = UserAccess.Create([], [new(PermissionKeys.ClubAccess, false)]);
        _room.UsersWithRights = [8, 9];
        var holder = new TestClient();
        var user = Admit(holder, 8, "holder");
        var visitor = new TestClient();
        visitor.SetHabbo(new Habbo { Id = 10, Username = "visitor", CurrentRoom = _room, Access = UserAccess.Empty, IgnoresComponent = new([]) });
        Assert.True(_room.GetRoomUserManager().AddAvatarToRoom(visitor));
        holder.Packets.Clear();
        visitor.Packets.Clear();
        var purchases = new GroupPurchaseService(
            Proxy<IGroupManager>((method, args) =>
            {
                if (method == "get_BadgePartIds") {
                    return GroupBadgeTestIds.Habbo;
                }

                args[7] = GroupWithAdmins();

                return true;
            }),
            Proxy<IRoomDataLoader>((_, args) => (args[1] = _room.Data) != null),
            Proxy<IWordFilterManager>((_, args) => args[0]), Proxy<ISettingsManager>((_, _) => "0"), new AccountSessionGate(), new TestGroupLimits(),
            Proxy<IGroupParticipationStore>((_, _) => 0), Proxy<IRoomManager>((_, args) => (args[1] = _room) != null),
            new RoomRightsService(null!, null!, null!), TestLogging.For<GroupPurchaseService>());

        await purchases.Purchase(_client, new("name", "", _room.Id, 1, 1, [new(1, 1, 4)]));

        Assert.NotNull(_room.Group);
        Assert.Empty(_room.UsersWithRights);
        Assert.Equal([ServerPacketHeader.YouAreNotControllerComposer, ServerPacketHeader.WiredPermissionsComposer, ServerPacketHeader.RaidProtectionCapabilityComposer],
            holder.Packets.Select(packet => packet.Header));
        Assert.False(RaidProtection(holder));
        Assert.False(user.Statusses.ContainsKey("flatctrl"));
        Assert.Empty(visitor.Packets);
    }

    private static bool IsControllerPacket((uint Header, byte[] Body) packet) =>
        packet.Header is ServerPacketHeader.YouAreControllerComposer or ServerPacketHeader.YouAreNotControllerComposer;

    private static uint ControllerLevel((uint Header, byte[] Body) packet) => packet.Header == ServerPacketHeader.YouAreControllerComposer ? packet.Body[^1] : 0u;

    private static bool RaidProtection(TestClient client) =>
        Assert.Single(client.Packets, packet => packet.Header == ServerPacketHeader.RaidProtectionCapabilityComposer).Body[^1] == 1;

    [Fact]
    public void RevocationRemovesGroupRightsButPreservesExplicitRoomRights()
    {
        var group = GroupWithAdmins(8);
        _room.Group = group;
        var member = new TestClient();
        var actor = Admit(member, 8, "member");
        group.TakeAdmin(8);
        member.Packets.Clear();
        _room.GetRoomUserManager().RefreshControllerRights(member);
        Assert.Equal(2, ControllerLevelSentTo(member));
        Assert.Equal("2", actor.Statusses["flatctrl"]);
        group.DeleteMember(8);
        member.Packets.Clear();
        _room.GetRoomUserManager().RefreshControllerRights(member);
        Assert.False(_room.CheckRights(member, false, true));
        Assert.Equal(0, ControllerLevelSentTo(member));
        Assert.False(actor.HasStatus("flatctrl"));
        _room.UsersWithRights = [];
        _room.UsersWithRights.Add(8);
        member.Packets.Clear();
        _room.GetRoomUserManager().RefreshControllerRights(member);
        Assert.Equal(1, ControllerLevelSentTo(member));
        Assert.True(_room.CheckRights(member, false, true));
        Assert.False(_room.CheckRights(member, true, true));
    }

    [Fact]
    public void GroupMemberWithIndividualRightsKeepsControllerLevelOne()
    {
        var group = GroupWithAdmins();
        group.PublishJoin(8);
        _room.UsersWithRights = [8];
        _room.Group = group;
        var member = new TestClient();
        var actor = Admit(member, 8, "member");

        Assert.Equal("/flatctrl 1//", Assert.Single(RoomUserStatusSnapshot.Capture([actor])).Status);
        Assert.Equal(1, ControllerLevelSentTo(member));
    }

    [Fact]
    public void OwnershipUsesTheAvatarIdAndGroupAdminNeverBecomesRoomOwner()
    {
        _room.Group = GroupWithAdmins(8);
        _room.UsersWithRights = [];
        var admin = new TestClient();
        Admit(admin, 8, _room.OwnerName);
        Assert.False(_room.CheckRights(admin, true, true));
        Assert.True(_room.CheckRights(admin, false, true));
        _client.GetHabbo().Username = "renamed_owner";
        Assert.True(_room.CheckRights(_client, true, true));
    }

    [Fact]
    public void RightsHolderEnteringAGroupRoomGetsGuestControllerLevel()
    {
        _room.Group = GroupWithAdmins();
        _room.UsersWithRights = [8];
        var holder = new TestClient();
        var actor = Admit(holder, 8, "guest");

        Assert.Equal("/flatctrl 1//", Assert.Single(RoomUserStatusSnapshot.Capture([actor])).Status);
        Assert.Equal(1, ControllerLevelSentTo(holder));
    }

    [Fact]
    public void GroupAdminEnteringAGroupRoomKeepsGroupAdminControllerLevel()
    {
        _room.Group = GroupWithAdmins(9);
        _room.UsersWithRights = [];
        var admin = new TestClient();
        var actor = Admit(admin, 9, "admin");

        Assert.Equal("/flatctrl 3//", Assert.Single(RoomUserStatusSnapshot.Capture([actor])).Status);
        Assert.Equal(3, ControllerLevelSentTo(admin));
    }

    [Fact]
    public void OwnerGivingRightsInAGroupRoomMakesTheAvatarAController()
    {
        _room.Group = GroupWithAdmins();
        _room.UsersWithRights = [];
        var stored = new List<int>();
        var store = Proxy<IRoomRightsStore>((method, args) =>
        {
            Assert.Equal("Assign", method);
            stored.Add((int)args[1]!);

            return null;
        });
        var rights = new RoomRightsService(store, null!, Proxy<ICacheManager>((_, _) => null));
        var holder = new TestClient();
        var actor = Admit(holder, 8, "guest");
        holder.Packets.Clear();

        rights.Assign(_room, _client, 8);

        Assert.Equal([8], stored);
        Assert.Equal([8], _room.UsersWithRights);
        Assert.Equal("/flatctrl 1//", Assert.Single(RoomUserStatusSnapshot.Capture([actor])).Status);
        Assert.Equal(1, ControllerLevelSentTo(holder));
    }

    private static Group GroupWithAdmins(params int[] admins) =>
        new(20, "group", "", "", RoomId, 7, null, 0, 1, 1, 0, false, new GroupMembershipSnapshot([], [.. admins], []));

    private static int ControllerLevelSentTo(TestClient client)
    {
        var controller = Assert.Single(client.Packets, packet => packet.Header is ServerPacketHeader.YouAreControllerComposer or ServerPacketHeader.YouAreNotControllerComposer);
        var body = new FlashIncomingPacket { Buffer = controller.Body };
        Assert.Equal(RoomId, body.ReadUInt());
        var level = controller.Header == ServerPacketHeader.YouAreControllerComposer ? body.ReadInt() : 0;
        Assert.False(body.HasDataRemaining());

        return level;
    }
}
