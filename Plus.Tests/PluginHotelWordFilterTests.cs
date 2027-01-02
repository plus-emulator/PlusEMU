using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.Database;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.HabboHotel.Rooms.Instance;
using Plus.HabboHotel.Users;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests;

// The hotel side of the word filter that plugins use. Room 42 has its own words.
public sealed class PluginHotelWordFilterTests
{
    private readonly Room _room = RoomWithWords("pizza", "moon");
    private bool _loaded = true;

    private IPluginEnvironment Hotel(params WordFilter[] words) => Hotel(TestGameClientManager.Empty, words);

    private IPluginEnvironment Hotel(IGameClientManager clients, params WordFilter[] words) =>
        new HotelPluginEnvironment(null!, clients, TestRoomSettings.Empty, TestLanguageManager.RoomItems, NullLoggerFactory.Instance)
        {
            WordFilter = Filter(words),
            Rooms = CatalogSnapshotTestSupport.Proxy<IRoomManager>((method, args) =>
            {
                // A room that is not loaded stays that way: only a load would give it here.
                var found = (uint)args[0]! == _room.Id && (method == nameof(IRoomManager.TryLoadRoom) || method == nameof(IRoomManager.TryGetRoom) && _loaded);
                args[1] = found ? _room : null;

                return found;
            }),
        };

    /// <summary>Who is online: the words that each player hides, by player id. A player with null has a client without a player.</summary>
    private static TestGameClientManager Online(params (int Id, string[]? Words)[] players)
    {
        var clients = players.ToDictionary(player => player.Id, player => HabbiconTestSupport.Client(player.Words == null
            ? null
            : new Habbo { Id = player.Id, Username = $"player{player.Id}", WordFilter = new(player.Words) }).Client);

        return new(id => clients.GetValueOrDefault(id));
    }

    private static WordFilterManager Filter(WordFilter[] words)
    {
        var filter = new WordFilterManager(CatalogSnapshotTestSupport.Proxy<IDatabase>((method, _) => throw new InvalidOperationException(method)));
        typeof(WordFilterManager).GetField("_filteredWords", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(filter, words.ToList());

        return filter;
    }

    private static Room RoomWithWords(params string[] words)
    {
        var room = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        room.Id = 42;
        room.WordFilterList = [.. words];
        typeof(Room).GetField("_filterComponent", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(room, new FilterComponent(room, null!));

        return room;
    }

    [Fact]
    public void TheWordsOfTheHotelAreReplacedAsRoomChatReplacesThem()
    {
        var hotel = Hotel(new WordFilter("bad", "***", true, false), new WordFilter("hell", "heck", false, false));

        Assert.Equal(("*** ***ly hello heck", false), hotel.FilterText("Bad BADly hello HELL", 0));
    }

    [Fact]
    public void ATextWithABannedWordIsMarkedByTheRuleForBannedWords()
    {
        var hotel = Hotel(new WordFilter("spam", "***", true, true));

        Assert.Equal(("*** here", true), hotel.FilterText("SPAM here", 0));
        Assert.Equal(("buy s.p_a m now", true), hotel.FilterText("buy s.p_a m now", 0));
    }

    [Fact]
    public void ACleanTextAndAnEmptyTextComeBackUnchanged()
    {
        var hotel = Hotel(new WordFilter("spam", "***", true, true));

        Assert.Equal(("Hello there.", false), hotel.FilterText("Hello there.", 0));
        Assert.Equal(("", false), hotel.FilterText("", 0));
    }

    [Fact]
    public void TheWordsOfALoadedRoomAreReplacedAfterTheWordsOfTheHotel()
    {
        var hotel = Hotel(new WordFilter("bad", "***", true, false), new WordFilter("sun", "moon", true, false));

        Assert.Equal(("*** Bobba Bobba", false), hotel.FilterText("bad Pizza sun", 42));
        Assert.Equal(("*** Pizza moon", false), hotel.FilterText("bad Pizza sun", 0));
    }

    [Fact]
    public void ARoomThatIsNotLoadedGetsOnlyTheFilterOfTheHotel()
    {
        _loaded = false;
        var hotel = Hotel(new WordFilter("bad", "***", true, false));

        Assert.Equal(("*** pizza", false), hotel.FilterText("bad pizza", 42));
        Assert.Equal(("*** pizza", false), hotel.FilterText("bad pizza", 99));
    }

    [Fact]
    public void TheSpacesAtTheEndOfATextStay()
    {
        var hotel = Hotel(new WordFilter("bad", "***", true, false));

        Assert.Equal(("***   ", false), hotel.FilterText("bad   ", 0));
        Assert.Equal(("*** Bobba  ", false), hotel.FilterText("bad pizza  ", 42));
    }

    [Fact]
    public void ARoomThatIsUnloadingDoesNotFailTheCall()
    {
        // An unloading room has given up its words while the hotel still finds it.
        _room.GetFilter().Cleanup();

        Assert.Equal(("*** pizza", false), Hotel(new WordFilter("bad", "***", true, false)).FilterText("bad pizza", 42));
    }

    [Fact]
    public void ATextIsGivenAsEachOnlineReaderWhoHidesAWordOfItSeesIt()
    {
        var hotel = Hotel(Online((7, ["apple"]), (8, ["pear"]), (9, []), (10, ["pie", "like"]), (11, null)));

        var hidden = hotel.HideFor("I like APPLE pie", [7, 8, 9, 10, 11, 12]);

        Assert.Equal([(7, "I like Bobba pie"), (10, "I Bobba APPLE Bobba")], hidden.OrderBy(answer => answer.PlayerId));
    }

    [Fact]
    public void TheWordsOfAReaderLeaveTheHotelAndRoomFilterOut()
    {
        var hotel = Hotel(Online((7, ["apple"])), new WordFilter("bad", "***", true, false));

        Assert.Equal([(7, "bad pizza Bobba  ")], hotel.HideFor("bad pizza apple  ", [7]));
        Assert.Empty(hotel.HideFor("bad pizza", [7]));
    }
}
