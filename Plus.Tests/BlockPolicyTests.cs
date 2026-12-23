using Plus.Communication.Flash;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.Friends;
using Plus.HabboHotel.Permissions;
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
    public void ABlockedUserCannotEnterARoomOfTheBlockerOrSendAGift()
    {
        var user = Blocked();

        Assert.True(BlockPolicy.RefusesRoom(user, Other));
        Assert.True(BlockPolicy.RefusesGift(user, Other));
        Assert.False(BlockPolicy.RefusesRoom(user, 3));
        Assert.False(BlockPolicy.RefusesGift(user, 3));
    }

    [Fact]
    public void TheBlockerStillEntersAndSendsGifts()
    {
        Assert.False(BlockPolicy.RefusesRoom(Blocker(), Other));
        Assert.False(BlockPolicy.RefusesGift(Blocker(), Other));
    }

    [Fact]
    public void ABlockStopsTradesAndGroupInvitationsInBothDirections()
    {
        foreach (var user in new[] { Blocker(), Blocked() }) {
            Assert.True(BlockPolicy.RefusesTrade(user, Other));
            Assert.True(BlockPolicy.RefusesGroupInvitation(user, Other));
            Assert.False(BlockPolicy.RefusesTrade(user, 3));
            Assert.False(BlockPolicy.RefusesGroupInvitation(user, 3));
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
    public void StaffStillEnterTheRooms() => Assert.False(BlockPolicy.RefusesRoom(Blocked(PermissionKeys.RoomBanOverride), Other));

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
            Assert.Equal((39, code), (packet.ReadInt(), packet.ReadInt()));
            Assert.Empty(user.Messenger.OutstandingFriendRequests);
        }
    }
}
