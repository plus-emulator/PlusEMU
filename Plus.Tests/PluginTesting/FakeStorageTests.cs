using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

[Table("scores")]
public sealed class ScoreRow
{
    [Key]
    public PlayerId PlayerId { get; set; }

    [Index]
    public long Points { get; set; }

    [MaxLength(8)]
    public string Title { get; set; } = "";

    public int Wins { get; set; }
}

[Table("votes")]
public sealed class VoteRow
{
    [Key(0)]
    public RoomId RoomId { get; set; }

    [Key(1)]
    public PlayerId PlayerId { get; set; }

    public DateTime At { get; set; }
}

[PlayerData("progress")]
public sealed class Progress
{
    public PlayerId PlayerId { get; set; }

    public long Xp { get; set; }
}

public sealed class XpOnChat : IEventHandler<PlayerChatted>
{
    public ValueTask HandleAsync(PlayerChatted e, EventContext context)
    {
        e.Player.Data<Progress>().Xp += 5;

        return ValueTask.CompletedTask;
    }
}

public sealed class FakeStorageTests
{
    [Fact]
    public async Task RowsAreStoredAsCopies()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(ScoreRow));
        var scores = hotel.Storage.Table<ScoreRow>();
        var row = new ScoreRow { PlayerId = new(1), Points = 10, Title = "ace" };

        await scores.UpsertAsync(row);
        row.Points = 99;

        Assert.Equal(10, (await scores.GetAsync(new PlayerId(1)))!.Points);
        Assert.Null(await scores.GetAsync(new PlayerId(2)));
        Assert.Equal(1, await scores.CountAsync());
    }

    [Fact]
    public async Task QueriesFollowTheRulesOfTheEmulator()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(ScoreRow));
        var scores = hotel.Storage.Table<ScoreRow>();

        foreach (var (id, points) in new[] { (1, 30L), (2, 10L), (3, 20L), (4, 20L) }) {
            await scores.UpsertAsync(new() { PlayerId = new(id), Points = points });
        }

        Assert.Equal([1, 3, 4], (await scores.TopAsync(row => row.Points, 3)).Select(row => row.PlayerId.Value));
        Assert.Equal([3, 4, 1], (await scores.RangeAsync(row => row.Points, 15, 30, 10)).Select(row => row.PlayerId.Value));
        Assert.Equal([1, 3], (await scores.RangeAsync(row => row.Points, 15, 30, 2, descending: true)).Select(row => row.PlayerId.Value));
        Assert.Equal([3, 4], (await scores.WhereAsync(row => row.Points, 20, 10)).Select(row => row.PlayerId.Value));
        Assert.Equal([1, 2], (await scores.GetManyAsync([new PlayerId(2), new PlayerId(1), new PlayerId(9)])).Select(row => row.PlayerId.Value));

        var unindexed = await Assert.ThrowsAsync<PluginCallException>(() => scores.TopAsync(row => row.Wins, 3).AsTask());
        Assert.Equal(CallError.Invalid, unindexed.Error);
        Assert.Contains("need a key column or a column with an index", unindexed.Message);
        await Assert.ThrowsAsync<PluginCallException>(() => scores.TopAsync(row => row.Points, 1001).AsTask());
        await Assert.ThrowsAsync<PluginCallException>(() => scores.UpsertAsync(new() { PlayerId = new(5), Title = "much too long" }).AsTask());
    }

    [Fact]
    public async Task AddCreatesTheRowAndCountsUp()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(ScoreRow));
        var scores = hotel.Storage.Table<ScoreRow>();

        Assert.Equal(5, await scores.AddAsync(row => row.Points, 5, new PlayerId(1)));
        Assert.Equal(12, await scores.AddAsync(row => row.Points, 7, new PlayerId(1)));
        Assert.True(await scores.DeleteAsync(new PlayerId(1)));
        Assert.False(await scores.DeleteAsync(new PlayerId(1)));
    }

    [Fact]
    public async Task AKeyOfTwoColumnsTakesBothValues()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(VoteRow));
        var votes = hotel.Storage.Table<VoteRow>();
        var at = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

        await votes.UpsertAsync(new() { RoomId = new(7), PlayerId = new(1), At = at });

        Assert.Equal(at, (await votes.GetAsync(new RoomId(7), new PlayerId(1)))!.At);
        await Assert.ThrowsAsync<ArgumentException>(() => votes.GetAsync(new RoomId(7)).AsTask());
    }

    [Fact]
    public async Task AFailedTransactionChangesNothing()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(ScoreRow), typeof(VoteRow));

        await Assert.ThrowsAsync<InvalidOperationException>(() => hotel.Storage.TransactionAsync(async storage =>
        {
            await storage.Table<ScoreRow>().UpsertAsync(new() { PlayerId = new(1), Points = 1 });
            await storage.Table<VoteRow>().UpsertAsync(new() { RoomId = new(7), PlayerId = new(1) });

            throw new InvalidOperationException("stop");
        }).AsTask());

        Assert.Equal(0, await hotel.Storage.Table<ScoreRow>().CountAsync());
        Assert.Equal(0, await hotel.Storage.Table<VoteRow>().CountAsync());
    }

    [Fact]
    public async Task PlayerDataIsLoadedAtLoginAndSavedAtLogout()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(Progress), typeof(XpOnChat));
        var frank = await hotel.InLobby("Frank");

        await hotel.SayAsync(frank, "one");
        await hotel.SayAsync(frank, "two");

        Assert.Equal(10, frank.Data<Progress>().Xp);
        Assert.Null(await hotel.Storage.Table<Progress>().GetAsync(frank.Id));

        await hotel.LogoutAsync(frank);

        Assert.Equal(10, (await hotel.Storage.Table<Progress>().GetAsync(frank.Id))!.Xp);
        Assert.Throws<InvalidOperationException>(() => frank.Data<Progress>());

        await hotel.LoginAsync(frank);
        Assert.Equal(10, frank.Data<Progress>().Xp);
    }

    [Fact]
    public async Task PlayerDataIsSavedEveryFiveSeconds()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(Progress), typeof(XpOnChat));
        var frank = await hotel.InLobby("Frank");
        await hotel.SayAsync(frank, "one");

        await hotel.AdvanceAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(5, (await hotel.Storage.Table<Progress>().GetAsync(frank.Id))!.Xp);
    }

    [Fact]
    public async Task OnlyPlayerDataClassesAreRows()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(Progress));
        var frank = await hotel.LoginAsync("Frank");

        Assert.Throws<InvalidOperationException>(() => frank.Data<ScoreRow>());
        await Assert.ThrowsAsync<InvalidOperationException>(() => hotel.Storage.Table<ScoreRow>().CountAsync().AsTask());
    }
}
