using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>A check mark goes through the line of events of a plugin. The number of the last finished event shows that the line moves.</summary>
[Collection(nameof(PluginProcessTests))]
public sealed class PluginCheckMarkTests
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(10);
    private static readonly TableSchema Stats = new("stats", true, [new("PlayerId", ColumnType.Int, 0, 1, false), new("Chats", ColumnType.Int, 0, 0, false)]);

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));

    private MarketplaceHotel Hotel(Action<FakePluginProcess>? each = null) =>
        new(new FakeLauncher(process =>
        {
            process.Events = ["PlayerChatted", "PlayerLoggedIn"];
            each?.Invoke(process);
        }), clock: _clock);

    private static ulong Number(JsonElement status, string field) => status.GetProperty(field).GetUInt64();

    private static async Task<ulong> Done(MarketplaceHotel hotel, string id = "echo") => Number(await hotel.Ask("status", id), "doneEvent");

    private static Task UntilDone(MarketplaceHotel hotel, ulong number, string id = "echo") =>
        PluginHarness.Until(() => Done(hotel, id).Result == number, $"the plugin finished event {number}, not {Done(hotel, id).Result}");

    private static void Chat(MarketplaceHotel hotel, string line) => new PluginEvents(hotel.Harness.Manager).PlayerChatted(42, 15, line, 0);

    private static Event[] Sent(MarketplaceHotel hotel) => hotel.Fake!.Current.EventsSeen.Where(seen => seen.Plugin != PluginChannel.NoPlugin).ToArray();

    [Fact]
    public async Task APluginWithoutAnyEventStillShowsThatItsLineMoves()
    {
        await using var hotel = await Hotel().Install("echo").Started();
        _clock.Advance(Every - TimeSpan.FromSeconds(1));
        await Task.Delay(100);
        Assert.Equal(0UL, await Done(hotel));

        _clock.Advance(TimeSpan.FromSeconds(1));
        await UntilDone(hotel, 1);
        _clock.Advance(Every);
        await UntilDone(hotel, 2);

        var status = await hotel.Ask("status", "echo");
        Assert.Equal((0UL, 1, 0), (Number(status, "savedEvent"), status.GetProperty("start").GetInt32(), status.GetProperty("restarts").GetInt32()));
    }

    [Fact]
    public async Task APluginThatDoesNotFinishItsEventsGetsOneMarkAndTheNumberStands()
    {
        await using var hotel = await Hotel(process => process.Handles = _ => false).Install("echo").Started();
        Chat(hotel, "one");

        for (var i = 0; i < 4; i++) {
            _clock.Advance(Every);
        }

        await PluginHarness.Until(() => Sent(hotel).Length == 2, "the mark is behind the event");
        await Task.Delay(100);
        Assert.Equal(2, Sent(hotel).Length);
        Assert.Equal(0UL, await Done(hotel));
    }

    [Fact]
    public async Task TheNumberIsTheLastFinishedEventAlsoWhileMoreEventsWait()
    {
        var handled = 0;
        await using var hotel = await Hotel(process => process.Handles = _ => Interlocked.Increment(ref handled) <= 2).Install("echo").Started();
        Chat(hotel, "one");
        Chat(hotel, "two");
        Chat(hotel, "three");

        await UntilDone(hotel, 2);
        await PluginHarness.Until(() => Sent(hotel).Length == 3, "the third event is there");
        Assert.Equal(2UL, await Done(hotel));
    }

    [Fact]
    public async Task AMarkWaitsInLineBehindTheEventsBeforeIt()
    {
        await using var hotel = await Hotel(process => process.Declare = [Stats]).Install("echo").Started();
        hotel.Harness.Hotel.Store.FailLoads = true;
        new PluginEvents(hotel.Harness.Manager).PlayerLoggedIn(PluginHarness.Frank);
        _clock.Advance(Every);
        await Task.Delay(300);
        Assert.Empty(Sent(hotel));
        Assert.Equal(0UL, await Done(hotel));

        hotel.Harness.Hotel.Store.FailLoads = false;

        await UntilDone(hotel, 2);
        Assert.Equal([1UL, 2UL], Sent(hotel).Select(seen => seen.Sequence));
        Assert.Equal((ushort)PluginEventType.PlayerLoggedIn, Sent(hotel)[0].Type);
    }

    [Fact]
    public async Task ANewProcessGetsNewMarksAndNoOldOne()
    {
        var handles = false;
        await using var hotel = await Hotel(process => process.Handles = _ => handles).Install("echo").Started();
        _clock.Advance(Every);
        await PluginHarness.Until(() => Sent(hotel).Length == 1, "the first process has a mark");
        handles = true;

        hotel.Fake!.Current.Kill();
        await PluginHarness.Until(() => hotel.Fake.Children.Count == 2, "a new process starts");
        await hotel.Harness.WaitFor("echo", PluginState.Active);
        Assert.Empty(Sent(hotel));

        _clock.Advance(Every);
        await UntilDone(hotel, 2);
        Assert.Single(Sent(hotel));
    }

    [Fact]
    public async Task APluginThatIsStoppedGetsNoMarkAndNoneIsKeptForTheNextVersion()
    {
        await using var hotel = await Hotel(process => process.Declare = [Stats]).Install("echo").Started();

        // The login waits for the rows of the player, and the mark waits behind it when the stop comes.
        hotel.Harness.Hotel.Store.FailLoads = true;
        new PluginEvents(hotel.Harness.Manager).PlayerLoggedIn(PluginHarness.Frank);
        _clock.Advance(Every);
        Assert.Equal(2, hotel.Harness.Status("echo").EventsWaiting);
        Assert.Equal("done", (await hotel.Do("echo", "5d0e", "stop", "echo", "5d0e", "now")).Text("result"));
        _clock.Advance(Every * 3);
        Assert.Equal(1, hotel.Harness.Status("echo").EventsWaiting);
        hotel.Harness.Hotel.Store.FailLoads = false;

        await hotel.Do("echo", "77aa", "start", "echo", "77aa", "after", "5d0e");
        Chat(hotel, "one");

        // The line of chat comes last, so everything before it has arrived too.
        await PluginHarness.Until(() => Sent(hotel).Any(seen => seen.Type == (ushort)PluginEventType.PlayerChatted), "the new version has the line of chat");
        Assert.Equal([(ushort)PluginEventType.PlayerLoggedIn, (ushort)PluginEventType.PlayerChatted], Sent(hotel).Select(seen => seen.Type));
    }

    [Fact]
    public async Task AnUploadedPluginGetsNoMarks()
    {
        await using var hotel = Hotel();
        hotel.Harness.Add("echo");
        await hotel.Started();

        _clock.Advance(Every * 2);
        await Task.Delay(100);

        Assert.Empty(Sent(hotel));
    }

    [Fact]
    public async Task ARealPluginFinishesTheMarksAndStillSavesItsLastEvent()
    {
        await using var hotel = new MarketplaceHotel(PluginHarness.RealLauncher(), clock: _clock).Install("saver");
        hotel.Harness.Hotel.Online.Add(PluginHarness.Frank);
        await hotel.Started();
        _clock.Advance(Every);
        await UntilDone(hotel, 1, "saver");
        Chat(hotel, "one");
        _clock.Advance(Every);
        await UntilDone(hotel, 3, "saver");

        var status = await hotel.Do("saver", "5d0e", "stop", "saver", "5d0e");

        Assert.Equal(("done", 3UL, 3UL), (status.Text("result"), Number(status, "savedEvent"), Number(status, "doneEvent")));
        Assert.Equal(1, hotel.Harness.Hotel.Store.Row("saver", "counts", 42)![1].Number);
        Assert.Equal(0, hotel.Harness.Status("saver").Failures);
    }
}
