using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Newcomers.Guide;

[Singleton]
public interface INewcomerJourneyStore
{
    NewcomerJourney? Find(int userId);

    /// <summary>Starts a journey. False when the player has one already.</summary>
    bool Start(int userId, NewcomerJourney journey);

    void Save(int userId, NewcomerJourney journey);

    /// <summary>The script of a day, or null when the guide has nothing to say that day.</summary>
    NewcomerGuideDay? Script(int day);

    /// <summary>The first day after this one that has a script or gifts.</summary>
    int? DayAfter(int day);
}

public sealed class NewcomerJourneyStore(IDatabase database) : INewcomerJourneyStore
{
    public NewcomerJourney? Find(int userId) => throw new NotImplementedException();

    public bool Start(int userId, NewcomerJourney journey) => throw new NotImplementedException();

    public void Save(int userId, NewcomerJourney journey) => throw new NotImplementedException();

    public NewcomerGuideDay? Script(int day) => throw new NotImplementedException();

    public int? DayAfter(int day) => throw new NotImplementedException();
}
