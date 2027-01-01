using System.Collections.Immutable;

namespace Plus.HabboHotel.Moderation.Sanctions;

/// <summary>The measures of a hotel in rising order. Each sanction on probation moves a player one step up.</summary>
public sealed class SanctionLadder(ImmutableArray<SanctionStep> steps)
{
    public static SanctionLadder Parse(string text) => throw new NotImplementedException();

    /// <summary>The next measure, or the one that the topic of a report asks for when that is heavier.</summary>
    public SanctionStep Next(int sanctionsOnProbation, SanctionStep topic) => throw new NotImplementedException();
}
