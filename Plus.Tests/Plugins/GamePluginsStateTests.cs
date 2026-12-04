using System.Runtime.CompilerServices;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>The game tells plugin processes when a player goes idle, wakes up, or gets a new name, look or motto.</summary>
public sealed class GamePluginsStateTests
{
    private readonly RecordingPluginEvents _events = new();
    private readonly GamePlugins _plugins = new();
    private readonly Room _lobby = RoomOf(15);
    private readonly Room _garden = RoomOf(16);

    public GamePluginsStateTests() => _plugins.Attach(_events);

    private static Habbo Player(int id = 42) => new() { Id = id, Username = "Frank", Look = "hr-100-61", Gender = "M", Motto = "hello" };

    private static Room RoomOf(uint id)
    {
        var room = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        room.Id = id;
        room.Name = "Room";

        return room;
    }

    private RoomUser Enter(Habbo habbo, Room room, int number = 1)
    {
        var avatar = new RoomUser(habbo.Id, room.Id, number, room, null, TestChatEmotions.Unused, TestRewardProgress.Unused) { UserId = habbo.Id, InternalRoomId = number };
        _plugins.PlayerEnteredRoom(habbo, room, avatar);

        return avatar;
    }

    [Fact]
    public void AnAvatarThatGoesIdleAndWakesUpIsTold()
    {
        var frank = Player();
        _plugins.PlayerLoggedIn(frank);
        var avatar = Enter(frank, _lobby);
        _events.Forget();

        _plugins.PlayerIdleChanged(avatar, _lobby, true);
        _plugins.PlayerIdleChanged(avatar, _lobby, false);

        Assert.Equal(["idle 42", "awake 42"], _events.Seen);
    }

    [Fact]
    public void AnAvatarThatPluginsDoNotKnowIsNotTold()
    {
        var frank = Player();
        var stranger = Player(43);
        _plugins.PlayerLoggedIn(frank);
        var old = Enter(frank, _lobby);
        Enter(frank, _garden, 2);
        var unknown = new RoomUser(43, _lobby.Id, 3, _lobby, null, TestChatEmotions.Unused, TestRewardProgress.Unused) { UserId = 43, InternalRoomId = 3 };
        _events.Forget();

        _plugins.PlayerIdleChanged(old, _lobby, true);
        _plugins.PlayerIdleChanged(unknown, _lobby, true);
        _plugins.PlayerProfileChanged(stranger);

        Assert.Empty(_events.Seen);
    }

    [Fact]
    public void TheListOfPlayersNamesTheIdleOnes()
    {
        var frank = Player();
        var grace = Player(43);
        _plugins.PlayerLoggedIn(frank);
        _plugins.PlayerLoggedIn(grace);
        var sleeping = Enter(frank, _lobby);
        Enter(grace, _lobby, 2);
        sleeping.IsAsleep = true;
        IReadOnlyList<int> idle = [];

        _plugins.WithOnlinePlayers((_, asleep) => idle = asleep);

        Assert.Equal([42], idle);
    }

    [Fact]
    public void ANewLookIsToldWithTheGenderInCapitals()
    {
        var frank = Player();
        _plugins.PlayerLoggedIn(frank);
        _events.Forget();
        frank.Look = "hr-200-61";
        frank.Gender = "f";
        frank.Motto = "new";
        frank.Username = "Franky";

        frank.ProfileChanged();

        Assert.Equal(["changed 42 Franky hr-200-61 F new"], _events.Seen);
    }

    [Fact]
    public void AChangeBeforeTheLoginOrAfterTheLogoutIsNotTold()
    {
        var frank = Player();
        frank.Plugins = _plugins;
        frank.ProfileChanged();
        _plugins.PlayerLoggedIn(frank);
        _plugins.PlayerLoggedOut(frank);
        _events.Forget();

        frank.ProfileChanged();

        Assert.Empty(_events.Seen);
    }

    [Fact]
    public void NothingIsToldWhileNoPluginProcessRuns()
    {
        var frank = Player();
        _plugins.PlayerLoggedIn(frank);
        var avatar = Enter(frank, _lobby);
        _events.Forget();
        _events.HasProcesses = false;

        _plugins.PlayerIdleChanged(avatar, _lobby, true);
        frank.ProfileChanged();

        Assert.Empty(_events.Seen);
    }

    [Fact]
    public void AFailureOfThePluginLayerDoesNotReachTheGame()
    {
        var frank = Player();
        _plugins.PlayerLoggedIn(frank);
        var avatar = Enter(frank, _lobby);
        _events.Fail = true;

        _plugins.PlayerIdleChanged(avatar, _lobby, true);
        frank.ProfileChanged();
    }
}
