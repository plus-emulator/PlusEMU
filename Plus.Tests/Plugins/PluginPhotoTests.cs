using System.Diagnostics;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>What a server plugin gives to a photo, so that its client part can draw in it.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginPhotoTests
{
    [Fact]
    public async Task APhotoGetsTheAnswerOfThePluginAndThePlayerGetsNothing()
    {
        await using var harness = await new PluginHarness().Add("talker").Add("echo").Started();
        IPluginEvents events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(PluginHarness.Frank with { RoomId = 0 });
        events.PlayerEnteredRoom(42, 15, "Lobby", 7, "Owner");

        // Echo draws nothing in photos, so it is not asked.
        var photo = Assert.Single(await events.PhotoAsync(42));

        Assert.Equal("talker", photo.Id);
        Assert.Equal("""{"name":"Frank","room":15}""", photo.Data.GetRawText());
        Assert.DoesNotContain(harness.Hotel.ClientSends, send => send.Name == "talker.photo");
    }

    [Fact]
    public async Task APluginThatDoesNotAnswerInTimeIsLeftOut()
    {
        await using var harness = await new PluginHarness(launcher: new FakeLauncher()).Add("talker").Started();
        IPluginEvents events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(PluginHarness.Frank);
        var time = Stopwatch.StartNew();

        Assert.Empty(await events.PhotoAsync(42));

        Assert.InRange(time.Elapsed, PluginManager.PhotoWait / 2, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task APluginThatIsOffIsNotAsked()
    {
        await using var harness = await new PluginHarness().Add("talker").Started();
        IPluginEvents events = new PluginEvents(harness.Manager);
        events.PlayerLoggedIn(PluginHarness.Frank);
        await harness.Manager.DisableAsync("talker");

        Assert.Empty(await events.PhotoAsync(42));
    }
}
