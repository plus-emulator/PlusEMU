namespace Plus.Tests.Plugins;

internal static class TestTimeouts
{
    /// <summary>A limit that only ends a test that would hang. No test waits for it on the passing path.</summary>
    public static CancellationToken Token(int seconds = 20) => new CancellationTokenSource(TimeSpan.FromSeconds(seconds)).Token;
}
