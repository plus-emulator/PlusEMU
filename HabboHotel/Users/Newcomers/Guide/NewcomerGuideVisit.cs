using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Users.Newcomers.Gifts;

namespace Plus.HabboHotel.Users.Newcomers.Guide;

/// <summary>What a guide can do in the room.</summary>
public interface INewcomerGuideStage
{
    void Say(string text);

    void Point(string element);

    void Follow(string link);

    void ShowMenu(IReadOnlyList<BotSkill> rows, bool open);

    /// <summary>The open gifts of a step, or null when there is nothing to take.</summary>
    NewcomerGiftStep? FindGifts(int day, int step);

    /// <summary>Lets the player take a gift of the step, in the gift window or in the menu of the guide.</summary>
    void OfferGifts(NewcomerGiftStep gifts, bool inWindow);

    /// <summary>Stores the day, step and line of the journey.</summary>
    void Save();

    /// <summary>The script of the day is over.</summary>
    void EndDay();
}

/// <summary>Plays the script of one day to one player, from the line the player has reached.</summary>
public sealed class NewcomerGuideVisit(NewcomerGuideDay script, NewcomerJourney journey, INewcomerGuideStage stage)
{
    public const int TicksPerSecond = 2;

    /// <summary>One step of the room clock.</summary>
    public void Tick() => throw new NotImplementedException();

    /// <summary>The player picked a row of the menu. Returns the gift to hand over, or null.</summary>
    public NewcomerGiftChoice? Choose(short skill, string data) => throw new NotImplementedException();

    /// <summary>The player closed the last help bubble.</summary>
    public void BubblesClosed() => throw new NotImplementedException();

    /// <summary>Goes on after the gift of the current step, when it was taken.</summary>
    public void GiftsTaken() => throw new NotImplementedException();
}
