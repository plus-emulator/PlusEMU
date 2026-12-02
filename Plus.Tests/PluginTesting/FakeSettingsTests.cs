using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

[Settings]
public sealed class DemoSettings
{
    public int Reward { get; set; } = 5;
    public bool Enabled { get; set; } = true;
    public TimeSpan Pause { get; set; } = TimeSpan.FromMinutes(1);
}

[Texts]
public sealed class DemoTexts
{
    public string Thanks { get; set; } = "Thank you, {0}.";
}

[Command("reward")]
public sealed class RewardCommand(ISettings<DemoSettings> settings, ITexts<DemoTexts> texts) : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context)
    {
        context.Reply($"{settings.Value.Reward} {settings.Value.Enabled} {settings.Value.Pause} {string.Format(texts.Value.Thanks, context.Player.Name)}");

        return ValueTask.CompletedTask;
    }
}

public sealed class SettingsWatcher : PluginBase
{
    public int Changes { get; private set; }

    public override ValueTask StartAsync(IPluginContext context, CancellationToken cancellation)
    {
        var settings = (ISettings<DemoSettings>)context.Services.GetService(typeof(ISettings<DemoSettings>))!;
        _ = settings.Value;
        settings.Changed += () => Changes++;

        return ValueTask.CompletedTask;
    }
}

[Schedule("00:01:00")]
public sealed class MinuteJob(IPlayers players) : IScheduledJob
{
    public async ValueTask RunAsync(CancellationToken cancellation)
    {
        foreach (var player in players.Online) {
            await player.WhisperAsync("tick");
        }
    }
}

[Schedule("00:00:00.100")]
public sealed class FastJob : IScheduledJob
{
    public int Runs { get; private set; }

    public ValueTask RunAsync(CancellationToken cancellation)
    {
        Runs++;

        return ValueTask.CompletedTask;
    }
}

public sealed class FakeSettingsTests
{
    [Fact]
    public async Task SettingsAndTextsHaveTheirDefaults()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(DemoSettings), typeof(DemoTexts), typeof(RewardCommand));
        var frank = await hotel.InLobby("Frank");

        await hotel.SayAsync(frank, ":reward");

        Assert.Equal(["5 True 00:01:00 Thank you, Frank."], frank.Whispers);
    }

    [Fact]
    public async Task TheOwnerCanSetValuesBeforeTheStart()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(options =>
        {
            options.Settings["reward"] = "8";
            options.Settings["enabled"] = "false";
            options.Texts["thanks"] = "Danke, {0}.";
        }, typeof(DemoSettings), typeof(DemoTexts), typeof(RewardCommand));
        var frank = await hotel.InLobby("Frank");

        await hotel.SayAsync(frank, ":reward");

        Assert.Equal(["8 False 00:01:00 Danke, Frank."], frank.Whispers);
    }

    [Fact]
    public async Task AValueThatDoesNotFitGivesTheDefaultAndAWarning()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(options => options.Settings["reward"] = "many", typeof(DemoSettings), typeof(DemoTexts), typeof(RewardCommand));
        var frank = await hotel.InLobby("Frank");

        await hotel.SayAsync(frank, ":reward");

        Assert.StartsWith("5 ", frank.Whispers[0]);
        Assert.Contains(hotel.Log, line => line.Level == PluginLogLevel.Warning && line.Message == "The value 'many' of 'demo.reward' is not a valid Int32. The default is used.");
    }

    [Fact]
    public async Task AChangeOfTheOwnerReachesThePlugin()
    {
        await using var hotel = await Fake.Start<SettingsWatcher>(typeof(DemoSettings), typeof(DemoTexts), typeof(RewardCommand));
        var frank = await hotel.InLobby("Frank");

        await hotel.ChangeSettingAsync("reward", "9");
        hotel.ChangeText("thanks", "Merci, {0}.");
        await hotel.SayAsync(frank, ":reward");

        Assert.Equal(["9 True 00:01:00 Merci, Frank."], frank.Whispers);
        Assert.Equal(1, ((SettingsWatcher)hotel.Instance).Changes);
        await Assert.ThrowsAsync<ArgumentException>(() => hotel.ChangeSettingAsync("no_such_setting", "1"));
    }

    [Fact]
    public async Task AJobRunsWhenItsTimeHasPassed()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(MinuteJob));
        var frank = await hotel.LoginAsync("Frank");

        await hotel.AdvanceAsync(TimeSpan.FromSeconds(59));
        Assert.Empty(frank.Whispers);

        await hotel.AdvanceAsync(TimeSpan.FromMinutes(2));
        Assert.Equal(["tick", "tick"], frank.Whispers);
        Assert.Equal(TimeSpan.FromSeconds(179), hotel.Now);
    }

    [Fact]
    public async Task AJobRunsAtMostFourTimesASecond()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(FastJob));

        await hotel.AdvanceAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(4, ((FastJob)hotel.Services.GetService(typeof(FastJob))!).Runs);
    }
}
