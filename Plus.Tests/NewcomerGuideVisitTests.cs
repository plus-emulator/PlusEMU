using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Users.Newcomers.Gifts;
using Plus.HabboHotel.Users.Newcomers.Guide;
using Xunit;

namespace Plus.Tests;

public sealed class NewcomerGuideVisitTests
{
    private static readonly NewcomerGuideChoice Proceed = new(NewcomerChoiceKind.Proceed, "${generic.proceed}", "", null);

    private static NewcomerGuideLine Say(string text, int pause = 1) => new(NewcomerLineKind.Say, text, pause);

    [Fact]
    public void TheGuideTalksWithPausesAndThenOpensItsMenu()
    {
        var world = new World([new(1, [Say("one", 2), Say("two")], [Proceed, new(NewcomerChoiceKind.Tour, "", "", null)])]);

        world.Tick(1);
        Assert.Equal(["say:one"], world.Events);
        world.Tick(3);
        Assert.Equal(["say:one"], world.Events);
        world.Tick(1);
        Assert.Equal(["say:one", "say:two"], world.Events);
        world.Tick(20);

        Assert.Equal(["say:one", "say:two", "menu:8=${generic.proceed},1|10=|12=:open"], world.Events);
    }

    [Fact]
    public void AStepWithoutChoicesGoesOnByItselfAndTheDayEndsAfterTheLastStep()
    {
        var world = new World([new(1, [Say("one")], []), new(3, [Say("three")], [])]);

        world.Tick(20);

        Assert.Equal(["say:one", "save:1:3:0", "say:three", "end"], world.Events);
    }

    [Theory]
    [InlineData("1", "say:two")]
    [InlineData("", "say:two")]
    [InlineData("2", "say:four")]
    public void AChoiceLeadsToItsStep(string data, string expected)
    {
        var world = new World([new(1, [], [Proceed, new(NewcomerChoiceKind.Proceed, "Skip", "", 4)]), new(2, [Say("two")], [Proceed]), new(4, [Say("four")], [Proceed])]);
        world.Tick(1);

        Assert.Null(world.Visit.Choose(BotSkill.Proceed, data));
        world.Tick(1);

        Assert.Contains(expected, world.Events);
    }

    [Theory]
    [InlineData(BotSkill.Proceed, "3")]
    [InlineData(BotSkill.Proceed, "2")]
    [InlineData(BotSkill.Proceed, "x")]
    [InlineData(BotSkill.Tour, "")]
    [InlineData(BotSkill.Link, "1")]
    public void OnlyAProceedRowThatIsInTheMenuGoesOn(short skill, string data)
    {
        var world = new World([new(1, [], [Proceed, new(NewcomerChoiceKind.Tour, "", "", null)]), new(2, [Say("two")], [])]);
        world.Tick(1);

        world.Visit.Choose(skill, data);
        world.Tick(5);

        Assert.DoesNotContain("say:two", world.Events);
    }

    [Fact]
    public void AChoiceWhileTheGuideTalksIsIgnored()
    {
        var world = new World([new(1, [Say("one", 5)], [Proceed]), new(2, [Say("two")], [])]);
        world.Tick(1);

        world.Visit.Choose(BotSkill.Proceed, "1");
        world.Tick(4);

        Assert.Equal(["say:one"], world.Events);
    }

    [Fact]
    public void ALinkRowCarriesItsLink()
    {
        var world = new World([new(1, [], [new(NewcomerChoiceKind.Link, "Shop, now", "catalog/open", null)])]);

        world.Tick(1);

        Assert.Equal(["menu:7=Shop now,catalog/open|12=:open"], world.Events);
    }

    [Fact]
    public void TheGiftWindowHoldsTheScriptUntilTheGiftIsTaken()
    {
        var world = new World([new(2, [new(NewcomerLineKind.Gift, "", 0), Say("after")], [])], new NewcomerJourney { Step = 2 });
        world.OpenGifts.Add(Gift(1, 2, ""));

        world.Tick(10);
        Assert.Equal(["offer:1:2", "menu:8=${generic.proceed},1|12="], world.Events);
        world.Visit.GiftsTaken();
        world.Tick(1);
        Assert.Equal(2, world.Events.Count);

        world.OpenGifts.Clear();
        world.Visit.GiftsTaken();
        world.Tick(1);
        Assert.Equal(["offer:1:2", "menu:8=${generic.proceed},1|12=", "menu:12=", "say:after"], world.Events);
    }

    [Fact]
    public void TheMenuOpensTheGiftWindowAgain()
    {
        var world = new World([new(1, [new(NewcomerLineKind.Gift, "", 0)], [])]);
        world.OpenGifts.Add(Gift(1, 1, ""));
        world.Tick(1);

        Assert.Null(world.Visit.Choose(BotSkill.Proceed, ""));

        Assert.Equal(["offer:1:1", "menu:8=${generic.proceed},1|12=", "offer:1:1"], world.Events);
    }

    [Fact]
    public void GiftsWithAMenuTextArePickedInTheMenu()
    {
        var world = new World([new(1, [new(NewcomerLineKind.Gift, "", 0), Say("after")], [])]);
        world.OpenGifts.Add(Gift(1, 1, "A cat", "A dog"));
        world.Tick(1);

        Assert.Equal(["ready:1:1", "menu:8=A cat,1|8=A dog,2|12=:open"], world.Events);
        Assert.Null(world.Visit.Choose(BotSkill.Proceed, "3"));
        Assert.Null(world.Visit.Choose(BotSkill.Proceed, "0"));
        Assert.Equal(new NewcomerGiftChoice(1, 1, 1), world.Visit.Choose(BotSkill.Proceed, "2"));
    }

    [Fact]
    public void AGiftThatIsGoneIsSkipped()
    {
        var world = new World([new(1, [new(NewcomerLineKind.Gift, "", 0), Say("after")], [Proceed])]);

        world.Tick(1);

        Assert.Equal(["say:after"], world.Events);
    }

    [Fact]
    public void HelpBubblesHoldTheScriptUntilTheLastOneIsClosed()
    {
        var world = new World([new(1, [new(NewcomerLineKind.Link, "helpBubble/add/CHAT_INPUT/a", 0), Say("after")], [Proceed])]);
        world.Tick(10);
        Assert.Equal(["link:helpBubble/add/CHAT_INPUT/a", "menu:8=${generic.proceed},1|12="], world.Events);

        world.Visit.BubblesClosed();
        world.Visit.BubblesClosed();
        world.Tick(1);

        Assert.Equal(["link:helpBubble/add/CHAT_INPUT/a", "menu:8=${generic.proceed},1|12=", "menu:12=", "say:after"], world.Events);
    }

    [Fact]
    public void TheMenuGoesOnWhenTheClientShowsNoHelpBubbles()
    {
        var world = new World([new(1, [new(NewcomerLineKind.Link, "helpBubble/add/CHAT_INPUT/a", 0), Say("after")], [Proceed])]);
        world.Tick(1);

        world.Visit.Choose(BotSkill.Proceed, "");
        world.Tick(1);

        Assert.Equal("say:after", world.Events[^1]);
    }

    [Fact]
    public void AnotherLinkAndTheArrowDoNotHoldTheScript()
    {
        var world = new World([new(1, [new(NewcomerLineKind.Link, "catalog/open", 1), new(NewcomerLineKind.Point, "INVENTORY", 1), Say("after")], []), new(2, [Say("next")], [Proceed])]);

        world.Tick(20);

        Assert.Equal(["link:catalog/open", "point:INVENTORY", "say:after", "point:", "save:1:2:0", "say:next"], world.Events[..6]);
    }

    [Fact]
    public void APlayerWhoComesBackIsGreetedAndTheScriptGoesOnWhereItStopped()
    {
        var journey = new NewcomerJourney { Step = 2, Line = 1 };
        var world = new World([new(1, [Say("one")], []), new(2, [Say("two"), Say("three")], [Proceed])], journey);

        world.Tick(20);

        Assert.Equal(["say:hello again", "say:three", "menu:8=${generic.proceed},1|12=:open"], world.Events);
    }

    [Fact]
    public void AStepThatIsNoLongerInTheScriptGoesOnWithTheNextOne()
    {
        var world = new World([new(1, [Say("one")], []), new(5, [Say("five")], [Proceed])], new NewcomerJourney { Step = 3 });

        world.Tick(20);

        Assert.Equal(["say:hello again", "save:1:5:0", "say:five"], world.Events[..3]);
    }

    private static NewcomerGiftStep Gift(int day, int step, params string[] menuTexts) =>
        new(day, step, [.. menuTexts.Select((text, index) => new NewcomerGift(index + 1, "", text, []))]);

    private sealed class World : INewcomerGuideStage
    {
        private readonly NewcomerJourney _journey;

        public List<string> Events { get; } = [];
        public List<NewcomerGiftStep> OpenGifts { get; } = [];
        public NewcomerGuideVisit Visit { get; }

        public World(IReadOnlyList<NewcomerGuideStep> steps, NewcomerJourney? journey = null)
        {
            _journey = journey ?? new NewcomerJourney();
            Visit = new(new(1, steps, [Say("hello again")]), _journey, this);
        }

        public void Tick(int times)
        {
            for (var i = 0; i < times; i++) {
                Visit.Tick();
            }
        }

        void INewcomerGuideStage.Say(string text) => Events.Add("say:" + text);
        public void Point(string element) => Events.Add("point:" + element);
        public void Follow(string link) => Events.Add("link:" + link);
        public void ShowMenu(IReadOnlyList<BotSkill> rows, bool open) =>
            Events.Add("menu:" + string.Join('|', rows.Select(row => $"{row.Id}={row.Data}")) + (open ? ":open" : ""));
        public NewcomerGiftStep? FindGifts(int day, int step) => OpenGifts.Find(gifts => gifts.Day == day && gifts.Step == step);
        public void OfferGifts(NewcomerGiftStep gifts, bool inWindow) => Events.Add($"{(inWindow ? "offer" : "ready")}:{gifts.Day}:{gifts.Step}");
        public void Save() => Events.Add($"save:{_journey.Day}:{_journey.Step}:{_journey.Line}");
        public void EndDay() => Events.Add("end");
    }
}
