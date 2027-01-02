using Dapper;
using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Packets.Incoming.Avatar;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Avatar;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.HotLooks;
using Xunit;

namespace Plus.Tests;

public sealed class HotLookTests
{
    private static readonly DateTimeOffset Now = new(2042, 2, 3, 12, 0, 0, TimeSpan.Zero);

    [FoundationRuntimeDatabaseFact]
    public Task TheMostWornLooksOfRecentPlayersComeFirst() => FoundationRuntimeDatabase.Run((database, connection) =>
    {
        connection.Execute("""
            INSERT INTO users (username, gender, look, last_online) VALUES
            ('a', 'F', 'hd-1', '2042-02-01'), ('b', 'M', 'hd-2', '2042-02-01'), ('c', 'M', 'hd-2', '2042-02-02'),
            ('d', 'M', 'hd-3', '2041-01-01'), ('e', 'M', '', '2042-02-01'), ('f', 'M', NULL, '2042-02-01'), ('g', 'M', 'hd-4', NULL)
            """);
        var store = new HotLookStore(database);
        Assert.Equal([new("M", "hd-2"), new("F", "hd-1")], store.MostWorn(Now.AddDays(-30), 20));
        Assert.Equal([new("M", "hd-2")], store.MostWorn(Now.AddDays(-30), 1));

        return Task.CompletedTask;
    });

    [Fact]
    public async Task ThePlayerGetsTheNumberThatHeAsksForFromACachedList()
    {
        var store = new CountingStore();
        var clock = new FakeTimeProvider(Now);
        var service = new HotLookService(store, new TestRoomSettings(new() { ["avatar.hot_looks.days"] = "7" }), clock);
        var (client, sent) = HabbiconTestSupport.Client(new Habbo { Id = 7 });
        await new GetHotLooksEvent(service).Parse(client, new Plus.Communication.Flash.FlashIncomingPacket { Buffer = new byte[] { 2 } });
        service.Show(client, 20);
        Assert.Equal([ServerPacketHeader.HotLooksComposer, ServerPacketHeader.HotLooksComposer], sent.Select(packet => packet.Header));
        Assert.Equal([2, 3], sent.Select(packet => (int)packet.Payload[3]));
        Assert.Equal([Now.AddDays(-7)], store.Reads);
        clock.Advance(TimeSpan.FromMinutes(11));
        service.Show(client, 20);
        Assert.Equal(2, store.Reads.Count);
    }

    [Fact]
    public void ALookIsAGenderAndAFigure()
    {
        var packet = new HabbiconTestSupport.RecordingPacket();
        new HotLooksComposer([new("F", "hd-1")]).Compose(packet);
        Assert.Equal([1, "F", "hd-1"], packet.Writes);
    }

    private sealed class CountingStore : IHotLookStore
    {
        public List<DateTimeOffset> Reads { get; } = [];

        public IReadOnlyList<HotLook> MostWorn(DateTimeOffset since, int limit)
        {
            Reads.Add(since);

            return [new("M", "hd-2"), new("F", "hd-1"), new("F", "hd-5")];
        }
    }
}
