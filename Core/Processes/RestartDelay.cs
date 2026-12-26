namespace Plus.Core.Processes;

internal sealed class RestartDelay(int firstMs = RestartDelay.DefaultFirstMs, int longestMs = RestartDelay.DefaultLongestMs)
{
    internal const int DefaultFirstMs = 500;
    internal const int DefaultLongestMs = 30_000;
    internal static readonly TimeSpan StableAfter = TimeSpan.FromMinutes(1);

    private int _next = firstMs;

    internal TimeSpan Take()
    {
        var delay = TimeSpan.FromMilliseconds(_next);
        _next = Math.Min(_next * 2, longestMs);

        return delay;
    }
}
