using Microsoft.Extensions.Logging;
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
    public void OfferToOldPlayer(GameClient session) => throw new NotImplementedException();

    public void AnswerOldPlayerOffer(GameClient session, OldPlayerAnswer answer) => throw new NotImplementedException();

    public void EnterRoom(GameClient session, Room room) => throw new NotImplementedException();

    public Task TakeGifts(GameClient session, IReadOnlyList<NewcomerGiftChoice> choices) => throw new NotImplementedException();

    public Task Choose(GameClient session, int botId, short skill, string data) => throw new NotImplementedException();

    public void CloseBubbles(GameClient session) => throw new NotImplementedException();
}
