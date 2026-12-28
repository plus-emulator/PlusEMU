using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Plus.Communication.RCON;
using Plus.Communication.RCON.Commands.Hotel;
using Plus.HabboHotel.Users.Grants;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>What RCON answers when the emulator has an error while it does a <c>plugins</c> command.</summary>
public sealed class PluginCommandFaultTests
{
    private const string Code = "c0dec0dec0dec0dec0dec0dec0dec0de";
    private const string Text = "The command failed in the emulator. The log has the error.";
    private readonly MalformedPacketTests.RecordingLogger<PluginsCommand> _log = new(LogLevel.Trace);

    private Task<GrantOutcome> Run(IPluginService plugins, params string[] words) =>
        new PluginsCommand(plugins, _log, Options.Create(new RconConfiguration { Secret = "0123456789abcdef0123456789abcdef" })).Execute(words);

    private void AssertLogged(string command)
    {
        var (level, message, exception) = Assert.Single(_log.Entries);
        Assert.Equal((LogLevel.Error, $"The command [{command}] failed"), (level, message));
        Assert.NotNull(exception);
    }

    [Theory]
    [InlineData("echo", "plugins status echo", "status", "echo")]
    [InlineData("echo", "plugins stop echo 5d0e", "stop", "echo", "5d0e")]
    [InlineData("echo", "plugins stop echo 5d0e now", "stop", "echo", "5d0e", "now")]
    [InlineData("echo", "plugins start echo 77aa after 5d0e", "start", "echo", "77aa", "after", "5d0e")]
    [InlineData("", "plugins cancel 5d0e", "cancel", "5d0e")]
    [InlineData("echo", "plugins purge echo estimate", "purge", "echo", "estimate")]
    [InlineData("echo", "plugins purge echo plan", "purge", "echo", "plan", "3", "r1")]
    [InlineData("echo", "plugins purge echo run", "purge", "echo", "run", "r1", Code)]
    [InlineData("echo", "plugins purge echo cancel", "purge", "echo", "cancel", "r1")]
    [InlineData("echo", "plugins purge echo status", "purge", "echo", "status", "r1")]
    public async Task AnOperationThatBreaksOffAnswersWithAReasonCodeAndIsInTheLog(string id, string logged, params string[] words)
    {
        foreach (var error in new Exception[] { new InvalidCastException("On purpose."), new TimeoutException("On purpose.") }) {
            var log = _log.Entries.Count;

            var outcome = await Run(new Broken(error), words);

            Assert.Equal(("internal_error", false, Text), (outcome.Code, outcome.Succeeded, outcome.Detail));
            var result = JsonSerializer.SerializeToElement(outcome.Result);
            Assert.Equal((id, Text, "emulator_error"), (result.Text("id"), result.Text("reason"), result.Text("reasonCode")));
            var (level, message, exception) = _log.Entries[log];
            Assert.Equal((LogLevel.Error, $"The command [{logged}] failed", error), (level, message, exception));
        }
    }

    [Theory]
    [InlineData("list")]
    [InlineData("info", "echo")]
    [InlineData("enable", "echo")]
    [InlineData("disable", "echo")]
    [InlineData("reload")]
    [InlineData("reload", "echo")]
    [InlineData("restart")]
    [InlineData("forget", "echo")]
    public async Task ACommandWithLinesThatBreaksOffSaysSoInItsDetail(params string[] words)
    {
        var outcome = await Run(new Broken(new IOException("On purpose.")), words);

        Assert.Equal(("internal_error", null, Text), (outcome.Code, outcome.Result, outcome.Detail));
        AssertLogged("plugins " + string.Join(' ', words));
    }

    [FoundationSchemaDatabaseTheory]
    [InlineData("estimate")]
    [InlineData("plan", "3", "r1")]
    [InlineData("run", "r1", Code)]
    [InlineData("cancel", "r1")]
    [InlineData("status", "r1")]
    public async Task APurgeCommandWithoutItsDatabaseAnswersTheSame(params string[] words)
    {
        await using var hotel = await new PurgeHotel("off").Started();
        hotel.Hotel.Harness.Hotel.Purge = new(new HabbiconDatabaseTests.TestDatabase(hotel.Data.ConnectionString) { BeforeConnection = () => throw new IOException("On purpose.") });

        var outcome = await Run(new ManagerService(() => hotel.Hotel.Harness.Manager), ["purge", "echo", .. words]);

        Assert.Equal(("internal_error", Text), (outcome.Code, outcome.Detail));
        Assert.Equal("emulator_error", JsonSerializer.SerializeToElement(outcome.Result).Text("reasonCode"));
        AssertLogged($"plugins purge echo {words[0]}");
        Assert.DoesNotContain(Code, _log.Entries[0].Message);
    }

    private sealed class Broken(Exception error) : IPluginService
    {
        public IReadOnlyList<PluginStatus> List() => [];
        public Task<IReadOnlyList<string>> RunCommandAsync(string[] arguments, bool staff) => throw error;
        public Task StopAsync() => Task.CompletedTask;
    }
}
