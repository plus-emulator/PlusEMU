using System.Reflection;
using System.Runtime.CompilerServices;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.AI.Types;
using Plus.HabboHotel.Rooms.Chat.Pets.Locale;
using Plus.HabboHotel.Rooms.PathFinding;
using Xunit;

namespace Plus.Tests;

[Collection("TemporaryAvatarBudget")]
public class TemporaryAvatarTests
{
    private const string Plugin = "stress";

    public TemporaryAvatarTests() => TemporaryAvatarBudget.Reset();

    private static TemporaryAvatarRequest Player(int n, bool onHorse = false) => new(TemporaryAvatarKind.Player, $"Player{n}", $"hd-180-{n}", n % 2 == 0 ? "M" : "F", onHorse);

    private static TemporaryAvatarRequest Bot(int n) => new(TemporaryAvatarKind.Bot, $"Bot{n}", $"hd-180-{n}", "M", false);

    private static (string? Refusal, int[] Ids) Add(RoomUserManager manager, int amount, Func<int, TemporaryAvatarRequest>? make = null, string owner = Plugin) =>
        manager.AddTemporaryAvatars(owner, [.. Enumerable.Range(1, amount).Select(make ?? (n => Player(n)))], null, 0, new NoPetLocale());

    [Fact]
    public void TemporaryPlayersAreAvatarsWithoutAccountThatAreNeverSaved()
    {
        var store = new RecordingStore();
        var (manager, _) = CreateRoom(store);

        var (refusal, ids) = Add(manager, 30);

        Assert.Null(refusal);
        Assert.Equal(30, ids.Distinct().Count());
        Assert.False(manager.HasPlayers());
        Assert.Empty(manager.GetRoomUsers());
        Assert.Equal(0, manager.PetCount);
        Assert.All(manager.GetUserList(), user =>
        {
            Assert.Contains(user.VirtualId, ids);
            Assert.True(user.HabboId < 0);
            Assert.NotNull(user.Temporary);
            Assert.Null(user.GetClient());
            Assert.False(user.IsBot);
            Assert.False(user.NeedsAutokick);
        });
        Assert.Equal("Player1", manager.GetRoomUserByVirtualId(ids[0])!.Temporary!.Name);

        Assert.Equal(30, manager.RemoveTemporaryAvatars(Plugin, null));
        Assert.Empty(manager.GetUserList());
        manager.UpdatePets();
        manager.Dispose();
        Assert.Empty(store.Calls);
    }

    [Fact]
    public void TemporaryBotsAreFreeRoamingGenericBotsWithTheirOwnLook()
    {
        var (manager, _) = CreateRoom();

        var (_, ids) = Add(manager, 5, Bot);

        Assert.All(ids, id =>
        {
            var bot = manager.GetRoomUserByVirtualId(id)!;
            var data = Assert.IsType<RoomBot>(bot.BotData);
            Assert.True(data.IsTemporary);
            Assert.True(data.Id < 0);
            Assert.Equal("freeroam", data.WalkingMode);
            Assert.IsType<GenericBot>(bot.BotAi);
            Assert.Equal(bot.VirtualId, data.VirtualId);
        });
        Assert.Equal("hd-180-3", Assert.IsType<RoomBot>(manager.GetRoomUserByVirtualId(ids[2])!.BotData).Look);
    }

    [Fact]
    public void OnlyTheOwnerRemovesOrOrdersItsAvatarsAndOrdinaryBotsStay()
    {
        var (manager, _) = CreateRoom();
        var speeches = new List<HabboHotel.Rooms.AI.Speech.RandomSpeech>();
        var regular = manager.DeployBot(new(42, 0, "generic", "stand", "Regular", "", "hd-180-1",
            1, 1, 0, 0, 0, 0, 0, 0, ref speeches, "M", 0, 1, false, 60, false, 0), null!);
        var (_, mine) = Add(manager, 10);
        var (_, theirs) = Add(manager, 4, Bot, owner: "other");

        Assert.NotNull(manager.OrderTemporaryAvatar(Plugin, theirs[0], (2, 2), ""));
        Assert.NotNull(manager.OrderTemporaryAvatar(Plugin, regular.VirtualId, (2, 2), ""));
        Assert.Equal(0, manager.RemoveTemporaryAvatars(Plugin, [theirs[0], regular.VirtualId]));

        Assert.Equal(2, manager.RemoveTemporaryAvatars(Plugin, [mine[0], mine[1], theirs[1]]));
        Assert.Equal(12, manager.TemporaryEntityCount);
        Assert.Equal(8, manager.RemoveTemporaryAvatars(Plugin, null));
        Assert.Equal(4, manager.RemoveTemporaryAvatars("other", null));
        Assert.False(manager.HasPlayers());
        Assert.Same(regular, Assert.Single(manager.GetUserList()));
    }

    [Fact]
    public void AnOrderMakesTheAvatarWalk()
    {
        var (manager, _) = CreateRoom();
        var (_, ids) = Add(manager, 1);

        Assert.Null(manager.OrderTemporaryAvatar(Plugin, ids[0], (2, 2), "Hello"));
        Assert.NotNull(manager.OrderTemporaryAvatar(Plugin, ids[0], (9, 9), ""));

        var command = Assert.IsType<MoveCommand>(manager.GetRoomUserByVirtualId(ids[0])!.Movement.Commands.Read());
        Assert.Equal((2, 2), (command.X, command.Y));
    }

    [Fact]
    public void ARoomHoldsAtMostTwoThousandAndHorsesCount()
    {
        var (manager, _) = CreateRoom();

        Assert.Null(Add(manager, 1500).Refusal);
        Assert.Null(Add(manager, 499, Bot).Refusal);
        Assert.Contains("at most 2000", Add(manager, 2).Refusal);
        Assert.Null(Add(manager, 1).Refusal);
        Assert.Equal(2000, manager.TemporaryEntityCount);

        manager.RemoveTemporaryAvatars(Plugin, null);
        Assert.Contains("at most 2000", Add(manager, 1001, n => Player(n, onHorse: true)).Refusal);
        Assert.Empty(manager.GetUserList());
    }

    [Fact]
    public void TheHotelWideLimitCoversAllRoomsAndIsFreedOnDispose()
    {
        var rooms = Enumerable.Range(0, 3).Select(_ => CreateRoom().Manager).ToArray();

        Assert.Null(Add(rooms[0], 2000).Refusal);
        Assert.Null(Add(rooms[1], 2000).Refusal);
        Assert.Contains("at most 4000", Add(rooms[2], 1).Refusal);

        rooms[0].Dispose();
        Assert.Null(Add(rooms[2], 1).Refusal);
        rooms[1].RemoveTemporaryAvatars(Plugin, null);
        Assert.Null(Add(rooms[2], 1999).Refusal);
    }

    [Fact]
    public void ATileOutsideTheRoomIsRefused()
    {
        var (manager, _) = CreateRoom();

        Assert.NotNull(manager.AddTemporaryAvatars(Plugin, [Player(1)], (4, 0), 2, new NoPetLocale()).Refusal);
        Assert.NotNull(manager.AddTemporaryAvatars(Plugin, [Player(1)], (-1, 0), 2, new NoPetLocale()).Refusal);
        Assert.Null(manager.AddTemporaryAvatars(Plugin, [Player(1)], (3, 3), 4, new NoPetLocale()).Refusal);
        Assert.Equal((3, 3, 4), manager.GetUserList().Select(user => (user.X, user.Y, user.RotBody)).Single());
    }

    [Fact]
    public void AvatarsComeInAtADoorOutsideTheFloor()
    {
        var (manager, _) = CreateRoom(model: new RoomModel("door", 0, 1, 0, 2, "x000\rx000\r0000\r0000", 0, 0, false));

        Assert.Null(Add(manager, 3).Refusal);
        Assert.All(manager.GetUserList(), user => Assert.Equal((0, 1, 2), (user.X, user.Y, user.RotBody)));
        Assert.NotNull(manager.AddTemporaryAvatars(Plugin, [Player(1)], (0, 0), 2, new NoPetLocale()).Refusal);
    }

    [Fact]
    public void ADisposedRoomRefusesAndIgnoresTemporaryAvatarWork()
    {
        var (manager, _) = CreateRoom();
        var (_, ids) = Add(manager, 10);
        manager.Dispose();

        Assert.NotNull(Add(manager, 1).Refusal);
        Assert.NotNull(manager.OrderTemporaryAvatar(Plugin, ids[0], (1, 1), ""));
        Assert.Equal(0, manager.RemoveTemporaryAvatars(Plugin, null));
    }

    // Bypass Room's DB-loading constructor while retaining its real user manager and map.
    internal static (RoomUserManager Manager, Gamemap Map) CreateRoom(IRoomUserStore? store = null, RoomModel? model = null)
    {
        var room = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        model ??= new RoomModel("test", 1, 1, 0, 0, "0000\r0000\r0000\r0000", 0, 0, false);
        var map = new Gamemap(room, model, TestLogging.Navigation, TestRoomSettings.Empty, TestGroupManager.Empty, TestNavigationDatabase.Instance, TestNavigationRewards.Instance);
        var gameMap = new byte[4, 4];

        for (var x = 0; x < 4; x++) {
            for (var y = 0; y < 4; y++) {
                gameMap[x, y] = 1;
            }
        }

        typeof(Gamemap).GetProperty(nameof(Gamemap.GameMap))!.SetValue(map, gameMap);
        var manager = new RoomUserManager(room, store ?? TestRoomUserStore.Instance, TimeProvider.System, new TestRewardProgress(), TestChatEmotions.Unused,
            new TestBotAiFactory((_, virtualId) => new GenericBot(virtualId, new FakeWordFilter())), TestGameClientManager.Empty, TestItemRuntime.Travel, TestItemRuntime.Settings);
        typeof(Room).GetField("_gamemap", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(room, map);
        typeof(Room).GetField("_roomUserManager", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(room, manager);
        TestRoomUserSnapshots.Install(room);

        return (manager, map);
    }

    internal sealed class NoPetLocale : IPetLocale
    {
        public void Init() { }
        public string[] GetValue(string key) => [];
    }

    private sealed class RecordingStore : IRoomUserStore
    {
        public List<string> Calls { get; } = [];
        public void UpdateUserCount(uint roomId, int count) { }
        public void SavePet(RoomPetSave pet) => Calls.Add("pet");
        public void SaveBot(RoomBotSave bot) => Calls.Add("bot");
        public void RecordExit(uint roomId, int userId, DateTimeOffset exitedAt, int usersNow) => Calls.Add("exit");
    }
}
