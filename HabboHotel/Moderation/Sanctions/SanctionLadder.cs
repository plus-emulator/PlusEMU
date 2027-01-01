using System.Collections.Immutable;

namespace Plus.HabboHotel.Moderation.Sanctions;

/// <summary>The measures of a hotel in rising order. Each sanction on probation moves a player one step up.</summary>
public sealed class SanctionLadder(ImmutableArray<SanctionStep> steps)
{
    public static SanctionLadder Parse(string text)
    {
        ImmutableArray<SanctionStep> steps = [.. text.Split(',').Select(part => SanctionStep.TryParse(part, out var step) ? step : (SanctionStep?)null).OfType<SanctionStep>()];

        return new(steps.IsEmpty ? [SanctionStep.Alert] : steps);
    }

    /// <summary>The next measure, or the one that the topic of a report asks for when that is heavier.</summary>
    public SanctionStep Next(int sanctionsOnProbation, SanctionStep topic)
    {
        var next = steps[Math.Min(sanctionsOnProbation, steps.Length - 1)];

        return (topic.Kind, topic.Hours).CompareTo((next.Kind, next.Hours)) > 0 ? topic : next;
    }
}
