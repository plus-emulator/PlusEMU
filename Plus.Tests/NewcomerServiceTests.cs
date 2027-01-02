using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.Communication.Packets.Incoming.Navigator;
using Plus.Communication.Packets.Incoming.Newcomers;
using Plus.Communication.Packets.Outgoing;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Newcomers;
using Xunit;

namespace Plus.Tests;

public sealed class NewcomerServiceTests
{
    private static readonly DateTimeOffset Now = new(2040, 2, 3, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandlerPassesTheChosenRoomType()
    {
        string? chosen = null;
        var service = CatalogSnapshotTestSupport.Proxy<INewcomerService>((_, arguments) =>
        {
            chosen = (string?)arguments[1];

            return Task.CompletedTask;
        });

        await new SelectInitialRoomEvent(service).Parse(null!, HabbiconTestSupport.Incoming("11"));

        Assert.Equal("11", chosen);
    }

    [Theory]
    [InlineData(NewcomerSteps.Style | NewcomerSteps.Room, 0u, false, true, "ChooseStyle,ChooseRoom")]
    [InlineData(NewcomerSteps.Room, 0u, false, true, "ChooseRoom")]
    [InlineData(NewcomerSteps.None, 0u, false, true, "")]
    [InlineData(NewcomerSteps.Style | NewcomerSteps.Room, 0u, false, false, "")]
    [InlineData(NewcomerSteps.Style | NewcomerSteps.Room, 9u, false, true, "ChooseStyle")]
    [InlineData(NewcomerSteps.Style | NewcomerSteps.Room, 0u, true, true, "ChooseStyle")]
    public void TheLoginOpensTheScreensThatAreNotDone(NewcomerSteps steps, uint homeRoom, bool ownsARoom, bool enabled, string expected)
    {
        var world = new World { Enabled = enabled, OwnsARoom = ownsARoom };
        world.Habbo.NewcomerSteps = steps;
        world.Habbo.HomeRoom = homeRoom;

        Assert.Equal(expected, string.Join(',', world.Service.LoginActions(world.Habbo)));
    }

    [Theory]
    [InlineData(1, NoobnessLevel.Beginner)]
    [InlineData(23, NoobnessLevel.Beginner)]
    [InlineData(24, NoobnessLevel.New)]
    [InlineData(167, NoobnessLevel.New)]
    [InlineData(168, NoobnessLevel.Old)]
    public void TheHelpShrinksWithTheAgeOfTheAccount(int hours, NoobnessLevel expected)
    {
        var world = new World();
        world.Habbo.AccountCreatedAt = Now.AddHours(-hours);

        Assert.Equal(expected, world.Service.LevelOf(world.Habbo));
    }

    [Fact]
    public void AnAccountWithoutACreationDateIsOld()
    {
        var world = new World();
        world.Habbo.AccountCreatedAt = null;

        Assert.Equal(NoobnessLevel.Old, world.Service.LevelOf(world.Habbo));
    }

    [Fact]
    public void NobodyIsNewWhileTheFlowIsOff() => Assert.Equal(NoobnessLevel.Old, new World { Enabled = false }.Service.LevelOf(new Habbo { AccountCreatedAt = Now }));

    [Theory]
    [InlineData(null, false)]
    [InlineData(-13, true)]
    [InlineData(-11, false)]
    public void TheFirstLoginOfADayComesAfterAVisitOnAnEarlierDay(int? lastVisitHours, bool expected)
    {
        var world = new World();
        world.Habbo.LastOnlineAt = lastVisitHours is { } hours ? Now.AddHours(hours) : null;

        Assert.Equal(expected, world.Service.IsFirstLoginOfDay(world.Habbo));
    }

    [Fact]
    public void FinishingTheStyleStepKeepsTheRoomStep()
    {
        var world = new World();

        world.Service.FinishStyle(world.Habbo);

        Assert.Equal(NewcomerSteps.Room, world.Habbo.NewcomerSteps);
        Assert.Equal(["finish:7:Style"], world.Calls);
    }

    [Fact]
    public async Task ChoosingARoomCreatesItWithTheFurniTheHotelHas()
    {
        var world = new World();

        await world.Service.SelectRoom(world.Client, "10");

        Assert.Equal(["create:7:Newbie's  room:Newbie has entered the building:model_h:75:2403:610:0.0", "movein:7:501:chair_nt_polyfon"], world.Calls);
        Assert.Equal(new[] { ServerPacketHeader.SelectInitialRoomComposer, ServerPacketHeader.FlatCreatedComposer }, world.Sent.Select(packet => packet.Header));
        Assert.Equal(new byte[] { 0, 0, 0, 0, 1, 245 }, world.Sent[0].Payload);
        Assert.Equal(501u, world.Habbo.HomeRoom);
        Assert.Equal(NewcomerSteps.Style, world.Habbo.NewcomerSteps);
    }

    [Theory]
    [InlineData("99", NewcomerSteps.Room, false)]
    [InlineData("10", NewcomerSteps.Style, false)]
    [InlineData("10", NewcomerSteps.Room, true)]
    public async Task ARoomIsRefusedForAnUnknownTypeOrWhenTheStepIsDone(string type, NewcomerSteps steps, bool ownsARoom)
    {
        var world = new World { OwnsARoom = ownsARoom };
        world.Habbo.NewcomerSteps = steps;

        await world.Service.SelectRoom(world.Client, type);

        Assert.Empty(world.Calls);
        Assert.Equal(new byte[] { 0, 1, 0, 0, 0, 0 }, Assert.Single(world.Sent).Payload);
        Assert.Equal(0u, world.Habbo.HomeRoom);
    }

    [Fact]
    public async Task ARoomThatCannotBeFurnishedIsRemovedAndCanBeChosenAgain()
    {
        var world = new World { MoveInFails = true };

        await world.Service.SelectRoom(world.Client, "10");

        Assert.Equal("discard:501", world.Calls[^1]);
        Assert.Equal(new byte[] { 0, 1, 0, 0, 0, 0 }, Assert.Single(world.Sent).Payload);
        Assert.Equal(NewcomerSteps.Style | NewcomerSteps.Room, world.Habbo.NewcomerSteps);
        Assert.Equal(0u, world.Habbo.HomeRoom);
    }

    [Theory]
    [InlineData("77", 900u, 77u)]
    [InlineData("0", 900u, 900u)]
    [InlineData(null, 900u, 900u)]
    [InlineData("", 0u, null)]
    public void TheLobbyIsTheRoomOfTheHotelOrElseABusyRoom(string? setting, uint busyRoom, uint? expected)
    {
        var world = new World { LobbySetting = setting, BusyRoom = busyRoom };

        Assert.Equal(expected, world.Service.FindLobby());
    }

    [Theory]
    [InlineData("predefined_noob_lobby", 77u)]
    [InlineData("random_friending_room", 900u)]
    public async Task ASuggestedRoomOpensTheLobbyOrABusyRoom(string suggestion, uint expected)
    {
        var world = new World { LobbySetting = "77", BusyRoom = 900 };

        await new FindRandomFriendingRoomEvent(world.Rooms, world.Service).Parse(world.Client, HabbiconTestSupport.Incoming(suggestion));

        var sent = Assert.Single(world.Sent);
        Assert.Equal(ServerPacketHeader.RoomForwardComposer, sent.Header);
        Assert.Equal(new byte[] { 0, 0, (byte)(expected >> 8), (byte)expected }, sent.Payload);
    }

    [Fact]
    public async Task ASuggestionWithoutATextOpensABusyRoom()
    {
        var world = new World { LobbySetting = "77", BusyRoom = 900 };

        await new FindRandomFriendingRoomEvent(world.Rooms, world.Service).Parse(world.Client, HabbiconTestSupport.Incoming());

        Assert.Equal(new byte[] { 0, 0, 3, 132 }, Assert.Single(world.Sent).Payload);
    }

    private sealed class World : INewcomerStore
    {
        private static readonly RoomModel Model = new("model_h", 4, 4, 1, 2, "x", 0, 0, true);

        public bool Enabled { get; init; } = true;
        public bool OwnsARoom { get; init; }
        public bool MoveInFails { get; init; }
        public string? LobbySetting { get; init; }
        public uint BusyRoom { get; init; }
        public List<string> Calls { get; } = [];
        public Habbo Habbo { get; } = new() { Id = 7, Username = "Newbie", Access = UserAccess.Empty, AccountCreatedAt = Now, NewcomerSteps = NewcomerSteps.Style | NewcomerSteps.Room };
        public GameClient Client { get; }
        public List<(uint Header, byte[] Payload)> Sent { get; }
        public IRoomManager Rooms { get; }
        public NewcomerService Service { get; }

        public World()
        {
            (Client, Sent) = HabbiconTestSupport.Client(Habbo);
            Rooms = CatalogSnapshotTestSupport.Proxy<IRoomManager>((method, arguments) =>
            {
                if (method == nameof(IRoomManager.TryGetRandomLoadedRoom)) {
                    return BusyRoom == 0 ? null : new Room(new() { Id = BusyRoom }, [], TestLogging.Navigation, TestLogging.Logger, TestRoomAchievements.Unused, TestRoomOwners.Unused);
                }

                if (method == nameof(IRoomManager.TryGetModel)) {
                    arguments[1] = Model;

                    return true;
                }

                Calls.Add($"create:{((RoomOwner)arguments[0]!).Id}:{arguments[1]}:{arguments[2]}:{((RoomModel)arguments[6]!).Id}:{arguments[4]}:{arguments[7]}:{arguments[8]}:{arguments[9]}");

                return new RoomData { Id = 501 };
            });
            Service = new(this, Rooms,
                CatalogSnapshotTestSupport.Proxy<IRoomDataLoader>((_, _) => OwnsARoom ? new List<RoomData> { new() { Id = 3 } } : []),
                CatalogSnapshotTestSupport.Proxy<IItemDataManager>((_, arguments) => (string)arguments[0]! == "chair_nt_polyfon" ? new ItemDefinition { ItemName = "chair_nt_polyfon" } : null),
                new Settings(key => key switch { "newcomers.flow_enabled" => Enabled ? "1" : "0", "newcomers.lobby_room" => LobbySetting, _ => null }),
                new AccountSessionGate(), new FixedTimeProvider(Now), NullLogger<NewcomerService>.Instance);
        }

        public NewcomerRoom? FindRoom(string type) => type == "10"
            ? new("10", "%username%'s  room", "%username% has entered the building", "model_h", "2403", "610", "0.0", 75,
                [new("chair_nt_polyfon", 9, 9, 0, 4, "", ""), new("not_in_this_hotel", 1, 1, 0, 0, "", "")])
            : null;

        public void Finish(int userId, NewcomerSteps step) => Calls.Add($"finish:{userId}:{step}");

        public void MoveIn(int userId, uint roomId, NewcomerRoom room, IReadOnlyList<(ItemDefinition Definition, NewcomerRoomItem Place)> items)
        {
            Calls.Add($"movein:{userId}:{roomId}:{string.Join(',', items.Select(item => item.Definition.ItemName))}");

            if (MoveInFails) {
                throw new InvalidOperationException("The database is gone.");
            }
        }

        public void Discard(uint roomId) => Calls.Add($"discard:{roomId}");
    }

    private sealed class Settings(Func<string, string?> read) : ISettingsManager
    {
        public string TryGetValue(string value) => read(value) ?? "0";
        public string? GetOptionalValue(string key) => read(key);
        public Task Reload() => Task.CompletedTask;
    }
}
