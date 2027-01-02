namespace Plus.HabboHotel.Users.Newcomers.Guide;

public enum NewcomerLineKind
{
    /// <summary>The guide says the text.</summary>
    Say,

    /// <summary>The client follows the text as a link. Help bubbles hold the script until the player closed them.</summary>
    Link,

    /// <summary>An arrow points at the named part of the screen. An empty text takes the arrow away.</summary>
    Point,

    /// <summary>The player picks the gift of this step.</summary>
    Gift,
}

public enum NewcomerChoiceKind
{
    Proceed,
    Link,
    Tour,
}

public sealed record NewcomerGuideLine(NewcomerLineKind Kind, string Text, int PauseSeconds);

/// <summary>A row in the menu of the guide at the end of a step. Without a next step the script goes on with the step that follows.</summary>
public sealed record NewcomerGuideChoice(NewcomerChoiceKind Kind, string Label, string Link, int? NextStep);

public sealed record NewcomerGuideStep(int Step, IReadOnlyList<NewcomerGuideLine> Lines, IReadOnlyList<NewcomerGuideChoice> Choices);

/// <summary>What the guide does on one day, and what it says to a player who comes back during that day.</summary>
public sealed record NewcomerGuideDay(int Day, IReadOnlyList<NewcomerGuideStep> Steps, IReadOnlyList<NewcomerGuideLine> Greeting);
