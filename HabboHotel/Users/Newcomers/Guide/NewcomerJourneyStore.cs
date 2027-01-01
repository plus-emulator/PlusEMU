using Dapper;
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
    private const int GreetingDay = 0;

    public NewcomerJourney? Find(int userId)
    {
        using var connection = database.Connection();

        return connection.QuerySingleOrDefault<JourneyRow>("SELECT day AS Day, step AS Step, line AS Line, opens_on AS OpensOn, has_guide AS HasGuide, finished AS IsFinished " +
            "FROM user_newcomer_journeys WHERE user_id = @userId", new { userId })?.Capture();
    }

    public bool Start(int userId, NewcomerJourney journey)
    {
        using var connection = database.Connection();

        return connection.Execute("INSERT IGNORE INTO user_newcomer_journeys (user_id, day, step, line, opens_on, has_guide, finished) " +
            "VALUES (@userId, @Day, @Step, @Line, @OpensOn, @HasGuide, @IsFinished)", Parameters(userId, journey)) == 1;
    }

    public void Save(int userId, NewcomerJourney journey)
    {
        using var connection = database.Connection();
        connection.Execute("UPDATE user_newcomer_journeys SET day = @Day, step = @Step, line = @Line, opens_on = @OpensOn, has_guide = @HasGuide, finished = @IsFinished " +
            "WHERE user_id = @userId", Parameters(userId, journey));
    }

    public NewcomerGuideDay? Script(int day)
    {
        using var connection = database.Connection();
        var lines = connection.Query<LineRow>("SELECT day AS Day, step AS Step, kind AS Kind, text AS Text, pause_seconds AS PauseSeconds FROM newcomer_guide_lines " +
            "WHERE day IN (@GreetingDay, @day) ORDER BY step, position", new { GreetingDay, day }).ToLookup(line => line.Day);
        var choices = connection.Query<ChoiceRow>("SELECT step AS Step, kind AS Kind, label AS Label, link AS Link, next_step AS NextStep FROM newcomer_guide_choices " +
            "WHERE day = @day ORDER BY step, position", new { day }).ToLookup(choice => choice.Step);
        var ofDay = lines[day].ToLookup(line => line.Step);
        var steps = ofDay.Select(step => step.Key).Union(choices.Select(step => step.Key)).Order()
            .Select(step => new NewcomerGuideStep(step, [.. ofDay[step].Select(line => line.Capture())], [.. choices[step].Select(choice => choice.Capture())])).ToList();

        return steps.Count == 0 ? null : new(day, steps, [.. lines[GreetingDay].Select(line => line.Capture())]);
    }

    public int? DayAfter(int day)
    {
        using var connection = database.Connection();

        return connection.QuerySingle<int?>("SELECT MIN(day) FROM (SELECT day FROM newcomer_guide_lines UNION SELECT day FROM newcomer_guide_choices UNION SELECT day FROM newcomer_gifts) AS days " +
            "WHERE day > @day", new { day });
    }

    private static object Parameters(int userId, NewcomerJourney journey) => new
    {
        userId,
        journey.Day,
        journey.Step,
        journey.Line,
        OpensOn = journey.OpensOn.ToDateTime(TimeOnly.MinValue),
        journey.HasGuide,
        journey.IsFinished,
    };

    private sealed class JourneyRow
    {
        public int Day { get; set; }
        public int Step { get; set; }
        public int Line { get; set; }
        public DateTime OpensOn { get; set; }
        public bool HasGuide { get; set; }
        public bool IsFinished { get; set; }

        public NewcomerJourney Capture() => new() { Day = Day, Step = Step, Line = Line, OpensOn = DateOnly.FromDateTime(OpensOn), HasGuide = HasGuide, IsFinished = IsFinished };
    }

    private sealed class LineRow
    {
        public int Day { get; set; }
        public int Step { get; set; }
        public NewcomerLineKind Kind { get; set; }
        public string Text { get; set; } = string.Empty;
        public int PauseSeconds { get; set; }

        public NewcomerGuideLine Capture() => new(Kind, Text, PauseSeconds);
    }

    private sealed class ChoiceRow
    {
        public int Step { get; set; }
        public NewcomerChoiceKind Kind { get; set; }
        public string Label { get; set; } = string.Empty;
        public string Link { get; set; } = string.Empty;
        public int? NextStep { get; set; }

        public NewcomerGuideChoice Capture() => new(Kind, Label, Link, NextStep);
    }
}
