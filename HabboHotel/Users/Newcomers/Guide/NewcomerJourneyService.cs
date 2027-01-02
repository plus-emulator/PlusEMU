using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Outgoing.Newcomers;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users.Newcomers.Gifts;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Newcomers.Guide;

/// <summary>The answer of a player who had an account before the gifts of the first days existed.</summary>
public enum OldPlayerAnswer
{
    Accept = 0,
    Later = 1,
    Never = 2,
}

/// <summary>Leads a new player through the first days: the guide in the first room and the gifts.</summary>
[Singleton]
public interface INewcomerJourneyService
{
    /// <summary>Offers the gifts to a player who is too old to be led. The hotel turns this on with a setting.</summary>
    void OfferToOldPlayer(GameClient session);

    void AnswerOldPlayerOffer(GameClient session, OldPlayerAnswer answer);

    /// <summary>Brings the guide, or the gifts when there is no guide, to a player who entered a room.</summary>
    void EnterRoom(GameClient session, Room room);

    Task TakeGifts(GameClient session, IReadOnlyList<NewcomerGiftChoice> choices);

    /// <summary>The player picked a row in the menu of the guide.</summary>
    Task Choose(GameClient session, int botId, short skill, string data);

    void CloseBubbles(GameClient session);
}

public sealed class NewcomerJourneyService(INewcomerJourneyStore store, INewcomerGiftService gifts, INewcomerService newcomers, ISettingsManager settings,
    TimeProvider clock, ILogger<NewcomerJourneyService> logger) : INewcomerJourneyService
{
    private const string GuideSetting = "newcomers.guide_enabled";
    private const string OldPlayerSetting = "newcomers.old_player_gifts";
    private const int DefaultChatStyle = 2;

    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    public void OfferToOldPlayer(GameClient session) => Guard(session, habbo =>
    {
        if (!session.IsOlderClient && MayAcceptLate(habbo)) {
            session.Send(new NewUserExperienceNotCompleteComposer());
        }
    });

    public void AnswerOldPlayerOffer(GameClient session, OldPlayerAnswer answer) => Guard(session, habbo =>
    {
        if (answer is not (OldPlayerAnswer.Accept or OldPlayerAnswer.Never) || !MayAcceptLate(habbo)) {
            return;
        }

        var journey = new NewcomerJourney { OpensOn = Today, HasGuide = false, IsFinished = answer == OldPlayerAnswer.Never };

        if (!store.Start(habbo.Id, journey)) {
            return;
        }

        habbo.Journey = journey;

        if (!journey.IsFinished) {
            OfferDay(session, habbo, journey);
        }
    });

    public void EnterRoom(GameClient session, Room room) => Guard(session, habbo =>
    {
        if (session.IsOlderClient || !newcomers.IsEnabled || JourneyOf(habbo) is not { IsStarted: true, IsFinished: false } journey || journey.OpensOn > Today) {
            return;
        }

        if (!HasGuide(journey) || store.Script(journey.Day) is not { Steps.Count: > 0 } script) {
            OfferDay(session, habbo, journey);
        }
        else if (room.OwnerId == habbo.Id && habbo.HomeRoom == room.RoomId) {
            SendGuide(session, habbo, room, journey, script);
        }
    });

    public async Task TakeGifts(GameClient session, IReadOnlyList<NewcomerGiftChoice> choices)
    {
        if (session.GetHabbo() is not { Journey: { } journey } habbo) {
            return;
        }

        var day = journey.Day;
        await gifts.Take(session, choices);

        if (journey.Guide is { } guide) {
            guide.Visit?.GiftsTaken();
        }
        else if (gifts.Open(habbo, day).Count == 0) {
            EndDay(habbo, journey, day);
        }
    }

    public async Task Choose(GameClient session, int botId, short skill, string data)
    {
        if (session.GetHabbo() is { Journey.Guide: { } guide } && guide.BaseId == botId && guide.Visit?.Choose(skill, data) is { } gift) {
            await TakeGifts(session, [gift]);
        }
    }

    public void CloseBubbles(GameClient session) => session.GetHabbo()?.Journey?.Guide?.Visit?.BubblesClosed();

    private bool MayAcceptLate(Habbo habbo) => newcomers.IsEnabled && settings.GetOptionalValue(OldPlayerSetting) == "1" && newcomers.LevelOf(habbo) == NoobnessLevel.Old
        && !JourneyOf(habbo).IsStarted;

    private bool HasGuide(NewcomerJourney journey) => journey.HasGuide && settings.GetOptionalValue(GuideSetting) != "0";

    private NewcomerJourney JourneyOf(Habbo habbo) => habbo.Journey ??= store.Find(habbo.Id) ?? Begin(habbo);

    private NewcomerJourney Begin(Habbo habbo)
    {
        if (newcomers.LevelOf(habbo) == NoobnessLevel.Old) {
            return new() { IsStarted = false };
        }

        var journey = new NewcomerJourney { OpensOn = Today };
        store.Start(habbo.Id, journey);

        return journey;
    }

    private void SendGuide(GameClient session, Habbo habbo, Room room, NewcomerJourney journey, NewcomerGuideDay script)
    {
        var guide = new NewcomerGuideBot(habbo.Id);
        var day = journey.Day;
        var style = int.TryParse(settings.GetOptionalValue("newcomers.guide_chat_style"), out var chosen) ? chosen : DefaultChatStyle;
        var stage = new NewcomerGuideStage(session, guide, gifts, style, () => store.Save(habbo.Id, journey), () => EndDay(habbo, journey, day));
        guide.Visit = new(script, journey, stage);
        guide.PlayerLeft = () => LoseGuide(habbo, journey, guide);

        if (room.GetRoomUserManager().AddNewcomerGuide(guide, Text("newcomers.guide_name"), Text("newcomers.guide_motto"), Text("newcomers.guide_look"),
                settings.GetOptionalValue("newcomers.guide_gender") == "F" ? "F" : "M")) {
            journey.Guide = guide;
        }
    }

    private void LoseGuide(Habbo habbo, NewcomerJourney journey, NewcomerGuideBot guide)
    {
        if (ReferenceEquals(journey.Guide, guide)) {
            journey.Guide = null;
            store.Save(habbo.Id, journey);
        }
    }

    private void OfferDay(GameClient session, Habbo habbo, NewcomerJourney journey)
    {
        var day = journey.Day;
        var open = gifts.Open(habbo, day);

        if (open.Count == 0) {
            EndDay(habbo, journey, day);
        }
        else {
            gifts.Offer(session, open);
        }
    }

    private void EndDay(Habbo habbo, NewcomerJourney journey, int day)
    {
        lock (journey) {
            if (journey.Day != day || journey.IsFinished || journey.OpensOn > Today) {
                return;
            }

            var next = store.DayAfter(day);
            journey.Guide = null;
            journey.Offered = [];
            journey.Day = next ?? day;
            journey.Step = 1;
            journey.Line = 0;
            journey.OpensOn = Today.AddDays(1);
            journey.IsFinished = next == null;
            store.Save(habbo.Id, journey);
        }
    }

    private string Text(string key) => settings.GetOptionalValue(key) ?? "";

    // The first days are an extra: a fault in them must not stop a login or a room entry.
    private void Guard(GameClient session, Action<Habbo> step)
    {
        if (session.GetHabbo() is not { } habbo) {
            return;
        }

        try {
            step(habbo);
        }
        catch (Exception exception) {
            logger.LogError(exception, "The first days of user {UserId} could not go on", habbo.Id);
        }
    }
}
