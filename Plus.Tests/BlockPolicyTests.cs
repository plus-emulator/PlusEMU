using System.Diagnostics.CodeAnalysis;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Friends;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Navigator;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Blocks;
using Plus.HabboHotel.Users.Messenger;
using Xunit;

namespace Plus.Tests;

public sealed class BlockPolicyTests
{
    private const int Other = 2;

    private static Habbo User(PlayerBlocks blocks, params string[] permissions) => new() { Id = 1, Username = "me", Blocks = blocks, Access = EditorTestSupport.Access(permissions) };

    private static Habbo Blocker() => User(new([Other], []));

    private static Habbo Blocked(params string[] permissions) => User(new([], [Other]), permissions);

    [Fact]
    public void ABlockedUserCannotEnterFindGiftOrReachTheBlocker()
    {
        var user = Blocked();

        Assert.True(BlockPolicy.RefusesRoom(user, Other));
        Assert.Equal([Other], BlockPolicy.OwnersHiddenFrom(user));
        Assert.True(BlockPolicy.RefusesGift(user, Other));
        Assert.True(BlockPolicy.RefusesContact(user, Other));
        Assert.False(BlockPolicy.RefusesRoom(user, 3));
        Assert.False(BlockPolicy.RefusesGift(user, 3));
        Assert.False(BlockPolicy.RefusesContact(user, 3));
    }

    [Fact]
    public void TheBlockerKeepsTheOneSidedActions()
    {
        var user = Blocker();

        Assert.False(BlockPolicy.RefusesRoom(user, Other));
        Assert.Empty(BlockPolicy.OwnersHiddenFrom(user));
        Assert.False(BlockPolicy.RefusesGift(user, Other));
        Assert.False(BlockPolicy.RefusesContact(user, Other));
    }

    [Fact]
    public void ABlockStopsTradesGroupInvitationsAndRespectInBothDirections()
    {
        foreach (var user in new[] { Blocker(), Blocked() }) {
            Assert.True(BlockPolicy.RefusesTrade(user, Other));
            Assert.True(BlockPolicy.RefusesGroupInvitation(user, Other));
            Assert.True(BlockPolicy.RefusesRespect(user, Other));
            Assert.False(BlockPolicy.RefusesTrade(user, 3));
            Assert.False(BlockPolicy.RefusesGroupInvitation(user, 3));
            Assert.False(BlockPolicy.RefusesRespect(user, 3));
        }
    }

    [Fact]
    public void AFriendRequestIsRefusedWithTheSideThatBlocked()
    {
        Assert.Equal(FriendRequestError.BlockedByReceiver, BlockPolicy.RefusesFriendRequest(Blocked(), Other));
        Assert.Equal(FriendRequestError.BlockedBySender, BlockPolicy.RefusesFriendRequest(Blocker(), Other));
        Assert.Equal(FriendRequestError.BlockedByReceiver, BlockPolicy.RefusesFriendRequest(User(new([Other], [Other])), Other));
        Assert.Null(BlockPolicy.RefusesFriendRequest(Blocked(), 3));
    }

    [Fact]
    public void StaffStillEnterAndFindTheRooms()
    {
        var staff = Blocked(PermissionKeys.RoomBanOverride);

        Assert.False(BlockPolicy.RefusesRoom(staff, Other));
        Assert.Empty(BlockPolicy.OwnersHiddenFrom(staff));
    }

    [Fact]
    public void ABlockChangesOneSideAtATime()
    {
        var blocks = new PlayerBlocks([2], [3]);

        blocks.SetBlocked(4, true);
        blocks.SetBlockedBy(5, true);
        blocks.SetBlocked(2, false);
        blocks.SetBlockedBy(3, false);

        Assert.Equal([4], blocks.Blocked);
        Assert.Equal([5], blocks.BlockedBy);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheNavigatorHidesTheRoomsOfABlocker(bool search)
    {
        IReadOnlySet<int>? hidden = null;
        var store = CatalogSnapshotTestSupport.Proxy<INavigatorSearchStore>((_, args) =>
        {
            hidden = (IReadOnlySet<int>)args[2]!;

            return new uint[] { 11 };
        });
        var list = new SearchResultList(1, "", "favourites", "", true, 0, "", NavigatorViewMode.Regular, "my_favorites", "NOTHING", 0);
        var navigator = CatalogSnapshotTestSupport.Proxy<INavigatorManager>((method, args) => method switch
        {
            nameof(INavigatorManager.TryGetFeaturedRoom) => (args[1] = null) != null,
            nameof(INavigatorManager.GetCategoriessForSearch) => new List<SearchResultList> { list },
            _ => throw new InvalidOperationException(method)
        });
        var unused = CatalogSnapshotTestSupport.Proxy<IGroupManager>((method, _) => throw new InvalidOperationException(method));
        var rooms = CatalogSnapshotTestSupport.Proxy<IRoomManager>((method, _) => throw new InvalidOperationException(method));
        var user = Blocked();
        user.FavoriteRooms.Add(10u);
        user.FavoriteRooms.Add(11u);
        var service = new NavigatorSearchService(navigator, store, rooms, unused, new TwoOwners(), new MemoryNavigatorPreferenceStore());

        var found = service.Search(HabbiconTestSupport.Client(user).Client, "myworld_view", search ? "lab" : "");

        Assert.Equal([11u], Assert.Single(found.Results).Rooms.Select(room => room.Id));

        if (search) {
            Assert.Equal([Other], hidden);
        }
    }

    [Fact]
    public async Task ARefusedFriendRequestTellsTheSenderWhoBlocked()
    {
        foreach (var (user, code) in new[] { (Blocked(), 7), (Blocker(), 8) }) {
            var (client, sent) = HabbiconTestSupport.Client(user);
            user.Messenger = new HabboMessenger([], [], [], TimeProvider.System);
            var loader = CatalogSnapshotTestSupport.Proxy<IMessengerDataLoader>((method, _) => method == nameof(IMessengerDataLoader.CanReceiveFriendRequests)
                ? Task.FromResult((Other, false)) : throw new InvalidOperationException(method));
            var friends = new MessengerFriendMutationService(loader, new Plus.HabboHotel.Users.Authentication.AccountSessionGate(), TestGameClientManager.Empty);

            await new MessengerCommunicationService(null!, loader, null!, null!, null!, null!, new Plus.Communication.Packets.Outgoing.FriendList.MessengerCommunicationOutput(), friends,
                TestGameClientManager.Empty).RequestFriend(client, "other");

            var (header, payload) = Assert.Single(sent);
            Assert.Equal(ServerPacketHeader.MessengerErrorComposer, header);
            var packet = new FlashIncomingPacket { Buffer = payload };
            Assert.Equal((0, code), (packet.ReadInt(), packet.ReadInt()));
            Assert.Empty(user.Messenger.OutstandingFriendRequests);
        }
    }

    private sealed class TwoOwners : IRoomDataLoader
    {
        public List<RoomData> GetRoomsDataByOwnerSortByName(int ownerId) => [];

        public bool TryGetData(uint roomId, [NotNullWhen(true)] out RoomData? data)
        {
            data = new RoomData { Id = roomId, Name = "Room", OwnerId = roomId == 10 ? Other : 3 };

            return true;
        }
    }
}
