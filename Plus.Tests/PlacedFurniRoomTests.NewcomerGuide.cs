using Microsoft.Extensions.Logging.Abstractions;
using Plus.Communication.Packets.Outgoing;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.PathFinding;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Newcomers;
using Plus.HabboHotel.Users.Newcomers.Gifts;
using Plus.HabboHotel.Users.Newcomers.Guide;
using Xunit;

namespace Plus.Tests;

// The guide of a new player in the real room: the owner (7) is new, the visitor (8) is not.
public partial class PlacedFurniRoomTests
{
    [Fact]
    public void TheGuideComesToTheHomeRoomAndTalks()
    {
        var world = NewcomerHotel();

        world.Service.EnterRoom(_client, _room);

        var guide = Assert.Single(Guides());
        Assert.Equal(("Frank", "Hotel manager", "M"), (guide.BotData!.Name, guide.BotData.Motto, guide.BotData.Gender));
        Assert.True(guide.BotData.Id < 0);
        Assert.Equal(["start:7:1:1:0"], world.Calls);
        Talk(3);
        Assert.Equal(["Hello owner!"], ChatTexts(_client, ServerPacketHeader.ChatComposer));
        Assert.Contains(ServerPacketHeader.BotForceOpenContextMenuComposer, _client.Sent);
    }

    [Fact]
    public void TheGuideLooksAtTheDoor()
    {
        NewcomerHotel().Service.EnterRoom(_client, _room);

        var guide = Assert.Single(Guides());
        var door = _room.GetGameMap().Model;
        Assert.Equal(Rotation.Calculate(guide.X, guide.Y, door.DoorX, door.DoorY), guide.RotBody);
        Assert.Equal(guide.RotBody, guide.RotHead);
    }

    [Fact]
    public void TheGuideStaysAwayFromOtherRoomsOldPlayersAndADayThatIsNotOpen()
    {
        var world = NewcomerHotel();
        world.Service.EnterRoom(world.Visitor, _room);
        _client.GetHabbo().HomeRoom = 9;
        world.Service.EnterRoom(_client, _room);
        _client.GetHabbo().HomeRoom = RoomId;
        _client.GetHabbo().Journey = new() { Day = 2, OpensOn = new(2040, 2, 4) };
        world.Service.EnterRoom(_client, _room);
        _client.GetHabbo().Journey = new() { IsFinished = true };
        world.Service.EnterRoom(_client, _room);

        Assert.Empty(Guides());
        Assert.Empty(world.Offers);
    }

    [Fact]
    public void AnOlderClientKeepsTheFirstDaysForLater()
    {
        var world = NewcomerHotel();
        _client.IsOlderClient = true;

        world.Service.EnterRoom(_client, _room);

        Assert.Empty(Guides());
        Assert.Empty(world.Calls);
        Assert.Null(_client.GetHabbo().Journey);
    }

    [Theory]
    [InlineData("newcomers.flow_enabled")]
    [InlineData("newcomers.guide_enabled")]
    public void TheHotelCanTurnTheGuideOff(string setting)
    {
        var world = NewcomerHotel();
        world.Settings[setting] = "0";

        world.Service.EnterRoom(_client, _room);

        Assert.Empty(Guides());
        Assert.Equal(setting == "newcomers.guide_enabled" ? ["offer:1:2"] : [], world.Offers);
    }

    [Fact]
    public async Task WithoutTheGuideTheNextDayOpensWhenAllGiftsAreTaken()
    {
        var world = NewcomerHotel();
        world.Settings["newcomers.guide_enabled"] = "0";
        world.Service.EnterRoom(_client, _room);

        await world.Service.TakeGifts(_client, [new(1, 2, 0)]);

        Assert.Equal(["start:7:1:1:0", "take:1:2:0", "save:7:2:1:0:2040-02-04"], world.Calls);
        world.Service.EnterRoom(_client, _room);
        Assert.Equal(["offer:1:2"], world.Offers);
    }

    [Fact]
    public async Task OnlyTheOwnPlayerPicksFromTheMenuOfTheGuide()
    {
        var world = NewcomerHotel();
        world.Service.EnterRoom(_client, _room);
        var id = Assert.Single(Guides()).BotData!.Id;
        Talk(3);

        await world.Service.Choose(world.Visitor, id, BotSkill.Proceed, "1");
        await world.Service.Choose(_client, id - 1, BotSkill.Proceed, "1");
        Talk(1);
        Assert.Empty(world.Offers);

        await world.Service.Choose(_client, id, BotSkill.Proceed, "1");
        Talk(1);
        Assert.Equal(["offer:1:2"], world.Offers);

        await world.Service.TakeGifts(_client, [new(1, 2, 0)]);
        Talk(1);
        Assert.Equal("Bye", ChatTexts(_client, ServerPacketHeader.ChatComposer)[^1]);
    }

    [Fact]
    public async Task AfterTheLastStepTheGuideLeavesAndTheNextDayOpensTomorrow()
    {
        var world = NewcomerHotel();
        world.Service.EnterRoom(_client, _room);
        var id = Assert.Single(Guides()).BotData!.Id;
        Talk(3);
        await world.Service.Choose(_client, id, BotSkill.Proceed, "1");
        Talk(1);
        await world.Service.TakeGifts(_client, [new(1, 2, 0)]);

        Talk(60);

        Assert.Empty(Guides());
        Assert.Equal("save:7:2:1:0:2040-02-04", world.Calls[^1]);
        world.LastDay = true;
        _client.GetHabbo().Journey = new() { Day = 2, OpensOn = new(2040, 2, 3) };
        world.Service.EnterRoom(_client, _room);
        Talk(60);
        Assert.True(_client.GetHabbo().Journey!.IsFinished);
        Assert.Empty(Guides());
    }

    [Fact]
    public void TheGuideGoesWhenThePlayerLeavesAndComesBackOnlyOnce()
    {
        var world = NewcomerHotel();
        world.Service.EnterRoom(_client, _room);
        world.Service.EnterRoom(_client, _room);
        Assert.Single(Guides());
        Talk(1);

        _room.GetRoomUserManager().RemoveUserFromRoom(_client, false);
        Talk(1);

        Assert.Empty(Guides());
        Assert.Equal("save:7:1:1:1:2040-02-03", world.Calls[^1]);
    }

    [Fact]
    public void AnOldPlayerIsOnlyAskedWhenTheHotelWantsIt()
    {
        var world = NewcomerHotel();
        world.Service.OfferToOldPlayer(world.Visitor);
        Assert.Empty(world.Visitor.Sent);
        world.Service.AnswerOldPlayerOffer(world.Visitor, OldPlayerAnswer.Accept);
        Assert.Empty(world.Calls);
        world.Settings["newcomers.old_player_gifts"] = "1";
        world.Service.OfferToOldPlayer(_client);
        Assert.Empty(_client.Sent);

        world.Service.OfferToOldPlayer(world.Visitor);
        Assert.Equal([ServerPacketHeader.NewUserExperienceNotCompleteComposer], world.Visitor.Sent);
        world.Service.AnswerOldPlayerOffer(world.Visitor, OldPlayerAnswer.Accept);
        world.Service.AnswerOldPlayerOffer(world.Visitor, OldPlayerAnswer.Accept);

        Assert.Equal(["start:8:1:1:0"], world.Calls);
        Assert.Equal(["offer:1:2"], world.Offers);
        Assert.False(world.Visitor.GetHabbo().Journey!.HasGuide);
    }

    [Theory]
    [InlineData(OldPlayerAnswer.Never, 1)]
    [InlineData(OldPlayerAnswer.Later, 0)]
    [InlineData((OldPlayerAnswer)9, 0)]
    public void AnOldPlayerCanRefuseForGood(OldPlayerAnswer answer, int stored)
    {
        var world = NewcomerHotel();
        world.Settings["newcomers.old_player_gifts"] = "1";
        world.Service.OfferToOldPlayer(world.Visitor);

        world.Service.AnswerOldPlayerOffer(world.Visitor, answer);

        Assert.Equal(stored, world.Calls.Count);
        Assert.Empty(world.Offers);
        Assert.Equal(stored == 1, world.Visitor.GetHabbo().Journey?.IsFinished == true);
    }

    private IEnumerable<RoomUser> Guides() => _room.GetRoomUserManager().GetUserList().Where(user => user.IsBot);

    private void Talk(int ticks)
    {
        for (var i = 0; i < ticks; i++) {
            foreach (var guide in Guides().ToList()) {
                guide.BotAi!.OnTimerTick();
            }
        }
    }

    private NewcomerWorld NewcomerHotel()
    {
        var (_, _, _, visitor, _) = PrepareTwoUsers();
        _client.GetHabbo().HomeRoom = RoomId;
        _client.Sent.Clear();
        visitor.Sent.Clear();

        return new(visitor);
    }

    private sealed class NewcomerWorld : INewcomerJourneyStore, INewcomerGiftService, ISettingsManager
    {
        private bool _taken;

        public bool LastDay { get; set; }
        public TestClient Visitor { get; }
        public List<string> Calls { get; } = [];
        public List<string> Offers { get; } = [];
        public Dictionary<string, string> Settings { get; } = new()
        {
            ["newcomers.guide_name"] = "Frank",
            ["newcomers.guide_motto"] = "Hotel manager",
            ["newcomers.guide_look"] = "hd-180-1",
        };
        public NewcomerJourneyService Service { get; }

        public NewcomerWorld(TestClient visitor)
        {
            Visitor = visitor;
            Service = new(this, this,
                Proxy<INewcomerService>((method, arguments) => method switch
                {
                    "get_IsEnabled" => Settings.GetValueOrDefault("newcomers.flow_enabled") != "0",
                    _ => ((Habbo)arguments[0]!).Id == 7 ? NoobnessLevel.Beginner : NoobnessLevel.Old,
                }),
                this, new FixedTimeProvider(new(2040, 2, 3, 12, 0, 0, TimeSpan.Zero)), NullLogger<NewcomerJourneyService>.Instance);
        }

        public NewcomerJourney? Find(int userId) => null;

        public bool Start(int userId, NewcomerJourney journey)
        {
            Calls.Add($"start:{userId}:{journey.Day}:{journey.Step}:{journey.Line}");

            return true;
        }

        public void Save(int userId, NewcomerJourney journey) =>
            Calls.Add($"save:{userId}:{journey.Day}:{journey.Step}:{journey.Line}:{journey.OpensOn:yyyy-MM-dd}");

        public NewcomerGuideDay? Script(int day) => new(day,
            [
                new(1, [new(NewcomerLineKind.Say, "Hello %username%!", 1)], day == 1 ? [new(NewcomerChoiceKind.Proceed, "Go", "", null)] : []),
                new(2, [new(NewcomerLineKind.Gift, "", 0), new(NewcomerLineKind.Say, "Bye", 1)], []),
            ], []);

        public int? DayAfter(int day) => LastDay ? null : day + 1;

        public IReadOnlyList<NewcomerGiftStep> Open(Habbo habbo, int day) => _taken ? [] : [new(day, 2, [new(1, "", "", [])])];

        public void Offer(GameClient session, IReadOnlyList<NewcomerGiftStep> steps, bool inWindow = true)
        {
            session.GetHabbo().Journey!.Offered = steps;
            Offers.AddRange(steps.Select(step => $"offer:{step.Day}:{step.Step}"));
        }

        public Task Take(GameClient session, IReadOnlyList<NewcomerGiftChoice> choices)
        {
            _taken = true;
            Calls.AddRange(choices.Select(choice => $"take:{choice.Day}:{choice.Step}:{choice.Gift}"));

            return Task.CompletedTask;
        }

        public string TryGetValue(string value) => Settings.GetValueOrDefault(value, "0");
        public string? GetOptionalValue(string key) => Settings.GetValueOrDefault(key);
        public Task Reload() => Task.CompletedTask;
    }
}
