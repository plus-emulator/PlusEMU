namespace Plus.Tests;

internal static class TestDatabaseSettings
{
    internal static string Require(string variable) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"Set {variable} to a disposable database before running this test.");
}
