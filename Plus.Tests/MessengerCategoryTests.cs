using System.Collections.Immutable;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.FriendList;
using Plus.Core.Settings;
using Plus.HabboHotel.Cache;
using Plus.HabboHotel.Friends;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Messenger;
using Xunit;

namespace Plus.Tests;

/// <summary>Friend categories that a plugin shows go out in the official friend list messages.</summary>
public class MessengerCategoryTests
{
    private static readonly MessengerCategories SchoolAndWork = new(
        [new(2, "Work"), new(1, "School")],
        ImmutableDictionary<int, int>.Empty.Add(7, 1).Add(8, 2));

    [Fact]
    public void MessengerInitListsTheCategoriesAfterTheLimits()
    {
        var packet = new HabbiconTestSupport.RecordingPacket();

        new MessengerInitComposer(300, SchoolAndWork).Compose(packet);

        Assert.Equal(new object[] { 300, 300, 300, 2, 2, "Work", 1, "School" }, packet.Writes);
    }

    [Fact]
    public void MessengerInitWithoutCategoriesListsNone()
    {
        var packet = new HabbiconTestSupport.RecordingPacket();

        new MessengerInitComposer(300).Compose(packet);

        Assert.Equal(new object[] { 300, 300, 300, 0 }, packet.Writes);
    }

    [Fact]
    public void AFriendEntryCarriesTheCategoryOfTheFriend()
    {
        var packet = new HabbiconTestSupport.RecordingPacket();

        new BuddyListComposer([MessengerBuddySnapshot.Capture(Buddy(7, "Ada"), 1)], 1, 0).Compose(packet);

        Assert.Equal(1, packet.Writes[9]);
    }

    [Fact]
    public void AFriendListUpdateStartsWithTheCategories()
    {
        var packet = new HabbiconTestSupport.RecordingPacket();
        var update = MessengerBuddyModification.Capture(Buddy(8, "Bo"), BuddyModificationType.Updated, 2);

        new FriendListUpdateComposer([update], SchoolAndWork).Compose(packet);

        Assert.Equal(new object[] { 2, 2, "Work", 1, "School", 1, (int)BuddyModificationType.Updated, 8 }, packet.Writes.Take(8));
        Assert.Equal(2, packet.Writes[13]);
    }

    [Fact]
    public void AFriendWithoutAnEntryIsInCategoryZero()
    {
        Assert.Equal(1, SchoolAndWork.CategoryOf(7));
        Assert.Equal(0, SchoolAndWork.CategoryOf(99));
        Assert.Equal(0, MessengerCategories.None.CategoryOf(7));
    }

    [Fact]
    public void ShownCategoriesKeepOnlyFriendsAndNameTheFriendsWhoMoved()
    {
        var messenger = Messenger(Buddy(7, "Ada"), Buddy(8, "Bo"), Buddy(9, "Cy"));
        messenger.ShowCategories(new([new(1, "School")], ImmutableDictionary<int, int>.Empty.Add(7, 1)));
        IReadOnlyList<MessengerBuddy> moved = [];
        messenger.CategoriesShown += (_, args) => moved = args.Moved;

        messenger.ShowCategories(new([new(1, "School"), new(2, "Work")], ImmutableDictionary<int, int>.Empty.Add(7, 1).Add(8, 2).Add(500, 2)));

        Assert.Equal([8], moved.Select(buddy => buddy.Id));
        Assert.Equal(2, messenger.Categories.CategoryOf(8));
        Assert.False(messenger.Categories.FriendCategoryIds.ContainsKey(500));
        Assert.Equal(["School", "Work"], messenger.Categories.Categories.Select(category => category.Name));
    }

    [Fact]
    public async Task TheLastShownCategoriesAreAlsoTheLastOnesTold()
    {
        var messenger = Messenger(Buddy(7, "Ada"));
        var told = new List<string>();
        Task? second = null;
        messenger.CategoriesShown += (_, _) =>
        {
            var name = messenger.Categories.Categories[0].Name;

            if (second == null) {
                second = Task.Run(() => messenger.ShowCategories(new([new(1, "Work")], ImmutableDictionary<int, int>.Empty)));
                second.Wait(100);
            }

            told.Add(name);
        };

        messenger.ShowCategories(new([new(1, "School")], ImmutableDictionary<int, int>.Empty));
        await second!;

        Assert.Equal(["School", "Work"], told);
    }

    [Fact]
    public async Task CategoriesShownWhileTheFriendListGoesOutComeAfterIt()
    {
        var habbo = HabboWith(Buddy(7, "Ada"));
        var (client, sent) = HabbiconTestSupport.Client(habbo);
        habbo.Client = client;
        await new MessengerEventSynchronizer(Clients).UserLoggedIn(habbo);
        sent.Clear();
        var record = client.SendCallback!;
        Task? shown = null;
        client.SendCallback = args =>
        {
            var result = record(args);

            if (shown == null) {
                shown = Task.Run(() => habbo.Messenger!.ShowCategories(new([new(1, "School")], ImmutableDictionary<int, int>.Empty.Add(7, 1))));
                shown.Wait(100);
            }

            return result;
        };

        await new MessengerPresentationService(new RecordingConsoleStore(), CatalogSnapshotTestSupport.Proxy<ICacheManager>((_, _) => null),
            CatalogSnapshotTestSupport.Proxy<ISettingsManager>((_, _) => null)).ShowFriendList(client);
        await shown!;

        Assert.Equal([ServerPacketHeader.MessengerInitComposer, ServerPacketHeader.BuddyListComposer, ServerPacketHeader.FriendListUpdateComposer],
            sent.Select(packet => packet.Header));
    }

    [Fact]
    public async Task ShowingCategoriesSendsAFriendListUpdateWithTheMovedFriends()
    {
        var habbo = HabboWith(Buddy(7, "Ada"), Buddy(8, "Bo"));
        var (client, sent) = HabbiconTestSupport.Client(habbo);
        habbo.Client = client;
        await new MessengerEventSynchronizer(Clients).UserLoggedIn(habbo);
        sent.Clear();

        habbo.Messenger!.ShowCategories(new([new(1, "School")], ImmutableDictionary<int, int>.Empty.Add(8, 1)));

        var (header, payload) = Assert.Single(sent);
        Assert.Equal(ServerPacketHeader.FriendListUpdateComposer, header);
        var reader = new PayloadReader(payload);
        Assert.Equal(1, reader.Int());
        Assert.Equal((1, "School"), (reader.Int(), reader.Text()));
        Assert.Equal(1, reader.Int());
        Assert.Equal((int)BuddyModificationType.Updated, reader.Int());
        Assert.Equal(8, reader.Int());
    }

    [Fact]
    public async Task ALaterFriendUpdateKeepsTheCategoriesAndTheCategoryOfTheFriend()
    {
        var bo = Buddy(8, "Bo");
        var habbo = HabboWith(Buddy(7, "Ada"), bo);
        var (client, sent) = HabbiconTestSupport.Client(habbo);
        habbo.Client = client;
        await new MessengerEventSynchronizer(Clients).UserLoggedIn(habbo);
        habbo.Messenger!.ShowCategories(new([new(1, "School")], ImmutableDictionary<int, int>.Empty.Add(8, 1)));
        sent.Clear();

        habbo.Messenger.UpdateFriend(bo);

        var reader = new PayloadReader(Assert.Single(sent).Payload);
        Assert.Equal(1, reader.Int());
        Assert.Equal((1, "School"), (reader.Int(), reader.Text()));
        Assert.Equal((1, (int)BuddyModificationType.Updated, 8), (reader.Int(), reader.Int(), reader.Int()));
        Assert.Equal("Bo", reader.Text());
        reader.Int();
        reader.Bool();
        reader.Bool();
        reader.Text();
        Assert.Equal(1, reader.Int());
    }

    private static MessengerBuddy Buddy(int id, string name) =>
        new() { Id = id, Username = name, Look = $"look-{name}", Motto = "motto" };

    private static HabboMessenger Messenger(params MessengerBuddy[] friends) =>
        new(friends.ToDictionary(friend => friend.Id), new Dictionary<int, MessengerRequest>(), new List<int>(), new FixedTimeProvider(FixedTimeProvider.Epoch));

    private static Habbo HabboWith(params MessengerBuddy[] friends) => new() { Id = 1, Username = "Owner", Messenger = Messenger(friends) };

    private static IGameClientManager Clients { get; } = CatalogSnapshotTestSupport.Proxy<IGameClientManager>((_, _) => null);

    private sealed class PayloadReader(byte[] payload)
    {
        private int _offset;

        public int Int()
        {
            var value = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(_offset, 4));
            _offset += 4;

            return value;
        }

        public bool Bool() => payload[_offset++] != 0;

        public string Text()
        {
            var length = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(_offset, 2));
            var text = System.Text.Encoding.UTF8.GetString(payload, _offset + 2, length);
            _offset += 2 + length;

            return text;
        }
    }
}
