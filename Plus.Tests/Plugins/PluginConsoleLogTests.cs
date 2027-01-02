using Microsoft.Extensions.Logging;
using Plus.Core;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>What the server console writes to the log for the command "plugins".</summary>
public sealed class PluginConsoleLogTests
{
    private const string Code = "c0dec0dec0dec0dec0dec0dec0dec0de";
    private readonly MalformedPacketTests.RecordingLogger<PluginConsoleLogTests> _log = new(LogLevel.Trace);
    private readonly StringWriter _screen = new();

    [Theory]
    [InlineData("purge", "fish", "plan", "3", "r1")]
    [InlineData("PURGE", "fish", "plan", "3", "r1")]
    public void TheAnswerOfAPurgeIsOnTheScreenAndNotInTheLog(params string[] words)
    {
        ConsoleCommands.RunPlugins(new Service(() => [$"{{\"code\":\"{Code}\"}}"]), words, _log, _screen);

        Assert.Equal($"{{\"code\":\"{Code}\"}}{Environment.NewLine}", _screen.ToString());
        Assert.Empty(_log.Entries);
    }

    [Fact]
    public void EveryOtherAnswerIsInTheLog()
    {
        ConsoleCommands.RunPlugins(new Service(() => ["echo  1.0.0  Active"]), ["list"], _log, _screen);

        Assert.Equal("echo  1.0.0  Active", Assert.Single(_log.Entries).Message);
        Assert.Equal("", _screen.ToString());
    }

    [Fact]
    public void AnErrorInAPurgeIsLoggedWithoutTheCode()
    {
        ConsoleCommands.RunPlugins(new Service(() => throw new InvalidOperationException("The database is away.")), ["purge", "fish", "run", "r1", Code], _log, _screen);

        var (level, message, exception) = Assert.Single(_log.Entries);
        Assert.Equal((LogLevel.Error, "Error in command [plugins purge]"), (level, message));
        Assert.Equal("The database is away.", exception!.Message);
    }

    private sealed class Service(Func<IReadOnlyList<string>> answer) : IPluginService
    {
        public IReadOnlyList<PluginStatus> List() => [];
        public Task<IReadOnlyList<string>> RunCommandAsync(string[] arguments, bool staff) => Task.FromResult(answer());
        public Task StopAsync() => Task.CompletedTask;
    }
}
