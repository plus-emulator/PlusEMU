using System.Buffers.Binary;
using Dapper;
using Plus.Communication.Packets.Incoming.Groups;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Groups;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Xunit;

namespace Plus.Tests;

public sealed class GroupBlockTests
{
    private const int Owner = 7, Admin = 8, Member = 9, Stranger = 10;
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [FoundationRuntimeDatabaseFact]
    public Task ABlockedMemberLeavesAndCannotComeBack() => Run(async hotel =>
    {
        var (owner, sent) = hotel.Online(Owner);
        var (member, memberSent) = hotel.Online(Member);

        await new RemoveGroupMemberEvent(hotel.Removal).Parse(owner, HabbiconTestSupport.Incoming(hotel.Group.Id, Member, true));

        Assert.False(hotel.Group.IsMember(Member));
        Assert.Contains(sent, packet => packet.Header == ServerPacketHeader.UnknownGroupComposer);
        Assert.Equal(0, hotel.Count("group_memberships", Member));
        Assert.Equal((Owner, 1), (hotel.Connection.QuerySingle<int>("SELECT blocked_by FROM group_blocks"), hotel.Count("group_blocks", Member)));

        memberSent.Clear();
        await hotel.Participation.Join(member, hotel.Group.Id);
        Assert.Equal((ServerPacketHeader.HabboGroupJoinFailedComposer, 3), Number(Assert.Single(memberSent)));
        Assert.Equal(GroupInvitationResult.Blocked, hotel.Invitations.Invite(hotel.Group, Member, Owner, "Owner", 0));

        await new UnblockGroupMemberEvent(hotel.Members).Parse(owner, HabbiconTestSupport.Incoming(hotel.Group.Id, Member));
        await hotel.Participation.Join(member, hotel.Group.Id);
        Assert.True(hotel.Group.IsMember(Member));
    });

    [FoundationRuntimeDatabaseFact]
    public Task OnlyAManagerBlocksAndNobodyBlocksTheOwnerOrHimself() => Run(async hotel =>
    {
        var (admin, _) = hotel.Online(Admin);
        var (member, _) = hotel.Online(Member);
        await hotel.Removal.Block(member, hotel.Group.Id, Admin);
        await hotel.Removal.Block(member, hotel.Group.Id, Member);
        await hotel.Removal.Block(admin, hotel.Group.Id, Owner);
        Assert.Equal(0, hotel.Connection.ExecuteScalar<int>("SELECT COUNT(*) FROM group_blocks"));
        Assert.True(hotel.Group.IsMember(Member));

        await hotel.Removal.Block(admin, hotel.Group.Id, Member);
        await hotel.Members.Unblock(member, hotel.Group.Id, Member);
        Assert.Equal(1, hotel.Count("group_blocks", Member));

        await hotel.Removal.Block(admin, hotel.Group.Id, Admin);
        Assert.False(hotel.Group.IsMember(Admin));
        Assert.Equal(0, hotel.Count("group_blocks", Admin));
    });

    [FoundationRuntimeDatabaseFact]
    public Task NobodyIsBlockedWhileTheHotelHasBlockingSwitchedOff() => Run(async hotel =>
    {
        Assert.Equal("0", hotel.Connection.QuerySingle<string>("SELECT `value` FROM server_settings WHERE `key` = 'group.blocking.enabled'"));
        hotel.Settings.Values["group.blocking.enabled"] = "0";
        var (owner, _) = hotel.Online(Owner);
        var (member, _) = hotel.Online(Member);
        await hotel.Removal.Block(owner, hotel.Group.Id, Member);
        Assert.False(hotel.Group.IsMember(Member));
        Assert.Equal(0, hotel.Count("group_blocks", Member));
        await hotel.Participation.Join(member, hotel.Group.Id);

        hotel.Settings.Values["group.blocking.enabled"] = "1";
        await hotel.Removal.Block(owner, hotel.Group.Id, Member);
        Assert.Equal(1, hotel.Count("group_blocks", Member));
        hotel.Settings.Values["group.blocking.enabled"] = "0";
        await hotel.Participation.Join(member, hotel.Group.Id);
        Assert.True(hotel.Group.IsMember(Member));
    });

    [FoundationRuntimeDatabaseFact]
    public Task TheBlockedListShowsOnlyBlockedPlayers() => Run(async hotel =>
    {
        var (owner, _) = hotel.Online(Owner);
        await hotel.Removal.Block(owner, hotel.Group.Id, Member);
        var (total, rows) = new GroupMemberStore(hotel.Database).Page(hotel.Group.Id, Owner, GroupMembersRequest.Blocked, "", 0, 14);
        Assert.Equal((1, 4, Member), (total, Assert.Single(rows).Rank, rows[0].UserId));
    });

    [FoundationRuntimeDatabaseFact]
    public Task AcceptAllTakesEveryRequestOfAManager() => Run(async hotel =>
    {
        hotel.Connection.Execute("INSERT INTO group_requests (group_id, user_id) VALUES (@Id, 10), (@Id, 11)", new { hotel.Group.Id });
        var (member, _) = hotel.Online(Member);
        Assert.False(await hotel.Members.AcceptAll(member, hotel.Group.Id));
        Assert.Equal(2, hotel.Group.RequestCount);

        var (admin, sent) = hotel.Online(Admin);
        Assert.True(await hotel.Members.AcceptAll(admin, hotel.Group.Id));
        Assert.Equal(0, hotel.Group.RequestCount);
        Assert.True(hotel.Group.IsMember(Stranger));
        Assert.Equal((1, 1), (hotel.Count("group_memberships", Stranger), hotel.Count("group_memberships", 11)));
        Assert.Equal(0, hotel.Connection.ExecuteScalar<int>("SELECT COUNT(*) FROM group_requests"));
        Assert.DoesNotContain(sent, packet => packet.Header == ServerPacketHeader.HabboGroupJoinFailedComposer);
    }, Stranger, 11);

    [FoundationRuntimeDatabaseFact]
    public Task AcceptAllLeavesPlayersAtTheirLimitInTheList() => Run(async hotel =>
    {
        hotel.Connection.Execute("INSERT INTO group_requests (group_id, user_id) VALUES (@Id, 10), (@Id, 11)", new { hotel.Group.Id });
        hotel.Limits.Groups = 0;
        var (owner, sent) = hotel.Online(Owner);
        Assert.True(await hotel.Members.AcceptAll(owner, hotel.Group.Id));
        Assert.Equal(2, hotel.Group.RequestCount);
        Assert.Single(sent, packet => packet.Header == ServerPacketHeader.HabboGroupJoinFailedComposer);
    }, Stranger, 11);

    private static (uint, int) Number((uint Header, byte[] Payload) packet) => (packet.Header, BinaryPrimitives.ReadInt32BigEndian(packet.Payload));

    private static Task Run(Func<Hotel, Task> test, params int[] requests) => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        connection.Execute("INSERT INTO users (id, username) VALUES (7, 'Owner'), (8, 'Admin'), (9, 'Member'), (10, 'Stranger'), (11, 'Another')");
        connection.Execute("INSERT INTO user_statistics (id) VALUES (7), (8), (9), (10), (11)");
        connection.Execute("INSERT INTO `groups` (id, name, `desc`, badge, owner_id, room_id, state, colour1, colour2) VALUES (1, 'Crew', '', '', 7, 0, '0', 1, 1)");
        connection.Execute("INSERT INTO group_memberships (group_id, user_id, `rank`) VALUES (1, 7, 1), (1, 8, 1), (1, 9, 0)");
        connection.Execute(File.ReadAllText(HabbiconPacketTests.Repo("Database/Migrations/230_SmallFeatures.sql")));

        return test(new Hotel(database, connection, requests));
    });

    private sealed class Hotel
    {
        private readonly List<GameClient> _clients = [];

        public Hotel(IDatabase database, System.Data.IDbConnection connection, int[] requests)
        {
            (Database, Connection) = (database, connection);
            Group = new Group(1, "Crew", "", "", 0, Owner, Now, 0, 1, 1, 0, false, new([Member], [Owner, Admin], [.. requests]));
            var groups = CatalogSnapshotTestSupport.Proxy<IGroupManager>((method, args) => method switch
            {
                "TryGetGroup" => (args[1] = Group) != null,
                "GetGroupsForUser" => new List<Group>(),
                "GetColourCode" => "",
                _ => throw new NotSupportedException(method)
            });
            var clients = CatalogSnapshotTestSupport.Proxy<IGameClientManager>((method, args) =>
                method == "GetClientByUserId" ? _clients.FirstOrDefault(client => client.GetHabbo().Id == (int)args[0]!) : throw new NotSupportedException(method));
            var info = CatalogSnapshotTestSupport.Proxy<IGroupInfoSnapshotService>((_, _) => new GroupInfoSnapshot(1, Group.Type, "Crew", "", "", 0, "",
                Group.MemberCount, "", "Owner", false, false, false, false, 0, false, false));
            var rooms = CatalogSnapshotTestSupport.Proxy<IRoomManager>((_, _) => false);
            var identities = CatalogSnapshotTestSupport.Proxy<IGroupMemberIdentityLookup>((_, args) => new GroupMemberIdentity((int)args[0]!, "Name", "look"));
            var sessions = new AccountSessionGate();
            var invitations = new GroupInvitationStore(database);
            var blocks = new GroupBlockStore(database, Settings);
            var clock = new FixedTime();
            Participation = new(groups, info, clients, new GroupParticipationStore(database), sessions, Limits, invitations, blocks: blocks);
            Invitations = new(invitations, Participation, groups, clients, Limits, clock, blocks);
            Removal = new(groups, rooms, new TestRoomSettings(), clients, new GroupRemovalStore(database), sessions, _invitations: invitations, _blocks: blocks, _clock: clock);
            Members = new(groups, rooms, identities, new GroupMembershipMutationStore(database), clients, Participation, Limits, Invitations, blocks);
        }

        public IDatabase Database { get; }
        public System.Data.IDbConnection Connection { get; }
        public Group Group { get; }
        public ChangingLimits Limits { get; } = new();
        public TestRoomSettings Settings { get; } = new(new() { ["group.blocking.enabled"] = "1" });
        public GroupParticipationService Participation { get; }
        public GroupInvitationService Invitations { get; }
        public GroupRemovalService Removal { get; }
        public GroupMembershipMutationService Members { get; }

        public (GameClient Client, List<(uint Header, byte[] Payload)> Sent) Online(int userId)
        {
            var (client, sent) = HabbiconTestSupport.Client(new Habbo { Id = userId, Username = "user" + userId, Look = "look", HabboStats = new HabboStats(0, 0, 0, 0, 0, 0, 0, 0, 0, "") });
            _clients.Add(client);

            return (client, sent);
        }

        public int Count(string table, int userId) => Connection.ExecuteScalar<int>($"SELECT COUNT(*) FROM {table} WHERE user_id = @userId", new { userId });
    }

    private sealed class ChangingLimits : IGroupLimits
    {
        public int Groups { get; set; } = 50;
        public GroupMembershipLimit For(int userId) => new(Groups, false);
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
