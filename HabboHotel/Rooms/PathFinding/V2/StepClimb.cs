namespace Plus.HabboHotel.Rooms.PathFinding;

/// <summary>What a height difference adds to the cost of one step, for walking users and for furni that move towards a target.</summary>
internal static class StepClimb
{
    // A height difference below this counts as level.
    public const double Low = 0.45;
    public const double Full = 0.825;
    private const double DeepDrop = 0.95;

    /// <summary>A step straight at the goal does not go first when it climbs this much.</summary>
    public static bool LosesPriority(double rise) => rise is > Low and <= Full;

    /// <summary>A diagonal full climb or a diagonal drop costs as much as two straight steps. A straight climb and a deep diagonal drop are worth two diagonals.</summary>
    public static int Cost(double rise, bool diagonal, int step, int diagonalCost) => diagonal
        ? rise switch
        {
            > Full => step,
            <= -DeepDrop => 3 * diagonalCost,
            <= -Low => step,
            _ => diagonalCost
        }
        : rise > Low ? 2 * diagonalCost : 0;
}
