using Microsoft.Extensions.Logging;
using Plus.Communication.RCON.Commands.Hotel;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>Programs ask for the list again and again, so only a command that changes something is worth a line in the normal log.</summary>
public sealed class PluginCommandLogTests
{
    [Theory]
    [InlineData(LogLevel.Debug, "list")]
    [InlineData(LogLevel.Debug, "info", "echo")]
    [InlineData(LogLevel.Information, "enable", "echo")]
    [InlineData(LogLevel.Information, "disable", "echo")]
    [InlineData(LogLevel.Information, "reload")]
    [InlineData(LogLevel.Information, "reload", "echo")]
    [InlineData(LogLevel.Information, "restart")]
    [InlineData(LogLevel.Information, "restart", "echo")]
    [InlineData(LogLevel.Information, "forget", "echo")]
    public async Task TheAnswerOfACommandThatOnlyReadsIsLoggedForDebugging(LogLevel level, params string[] words)
    {
        await using var harness = new PluginHarness().Add("echo");
        await harness.Started();
        var log = new MalformedPacketTests.RecordingLogger<PluginsCommand>(LogLevel.Trace);

        var outcome = await new PluginsCommand(new ManagerService(() => harness.Manager), log).Execute(words);

        Assert.Equal(((IReadOnlyList<string>)outcome.Result!).Select(line => (level, line)), log.Entries.Select(entry => (entry.Level, entry.Message)));
    }
}
