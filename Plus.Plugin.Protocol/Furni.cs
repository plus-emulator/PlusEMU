namespace Plus.Plugin.Protocol;

/// <summary>The steps of a furni interaction. A registration names the steps that the plugin implements.</summary>
[Flags]
internal enum FurniHookStep : byte
{
    None = 0,
    Use = 1,
    WalkOn = 2,
    WalkOff = 4,
    Place = 8,
    Move = 16,
    All = Use | WalkOn | WalkOff | Place | Move,
}

internal static class FurniLimits
{
    public const int MostInteractions = 64;
    public const int MostBalls = 16;
    public const int MostRows = 64;
    public const int LongestPublicName = 56;
    public const int LargestSide = 32;
    public const int MostStates = 32;
}
