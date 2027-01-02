using Plus.HabboHotel.Users.Newcomers.Gifts;

namespace Plus.HabboHotel.Users.Newcomers.Guide;

/// <summary>How far a player is in the first days: the next line of the script, and the day it opens.</summary>
public sealed class NewcomerJourney
{
    public int Day { get; set; } = 1;
    public int Step { get; set; } = 1;
    public int Line { get; set; }
    public DateOnly OpensOn { get; set; }

    /// <summary>False for a player who takes the gifts without the guide.</summary>
    public bool HasGuide { get; set; } = true;

    public bool IsFinished { get; set; }

    /// <summary>False for a player who had an account before these days and did not accept the gifts.</summary>
    public bool IsStarted { get; init; } = true;

    /// <summary>The gift steps the client was offered and did not take yet.</summary>
    public IReadOnlyList<NewcomerGiftStep> Offered { get; set; } = [];

    /// <summary>The guide that is with the player now.</summary>
    public NewcomerGuideBot? Guide { get; set; }
}
