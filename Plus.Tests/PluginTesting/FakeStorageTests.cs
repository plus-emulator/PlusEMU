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

[PlayerData("levels")]
public sealed class Level
{
    public PlayerId PlayerId { get; set; }

    public int Number { get; set; } = 1;

    public string Title { get; set; } = "Newcomer";
}

[Table("visits")]
public sealed class VisitRow
{
    [Key]
    public PlayerId PlayerId { get; set; }

    public long Count { get; set; }

    public DateTime First { get; set; }
}

[Table("names")]
public sealed class NameRow
{
    [Key]
    public string Name { get; set; } = "";
}

[Table("tags")]
public sealed class TagRow
{
    [Key]
    public PlayerId PlayerId { get; set; }

    [Index]
    public string Tag { get; set; } = "";
}

[Table("short_names")]
public sealed class ShortNameRow
{
    [Key]
    [MaxLength(191)]
    public string Name { get; set; } = "";

    [Index]
    [MaxLength(191)]
    public string Tag { get; set; } = "";
}

[Table("notes")]
public sealed class NoteRow
{
    [Key]
    public int Id { get; set; }

    [Index]
    public int Room { get; set; }

    [MaxLength(5000)]
    public string Text { get; set; } = "";
}

[Table("wide")]
public sealed class WidestRow
{
    [Key]
    public int Id { get; set; }

    [MaxLength(63)]
    public string Title { get; set; } = "";

    [MaxLength(16_000)]
    public string Body { get; set; } = "";

    [MaxLength(318)]
    public string Note { get; set; } = "";
}

[Table("wide")]
public sealed class TooWideRow
{
    [Key]
    public int Id { get; set; }

    [MaxLength(63)]
    public string Title { get; set; } = "";

    [MaxLength(16_000)]
    public string Body { get; set; } = "";

    [MaxLength(319)]
    public string Note { get; set; } = "";
}

[Table("scores")]
public sealed class SecondScoreRow
{
    [Key]
    public PlayerId PlayerId { get; set; }
}

[Table("odd")]
public sealed class OddColumnRow
{
    [Key]
    public PlayerId PlayerId { get; set; }

    public int _hidden { get; set; }
}

[Table("twice")]
public sealed class TwiceRow
{
    [Key]
    public PlayerId PlayerId { get; set; }

    public int Count { get; set; }

    public int count { get; set; }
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
    public async Task AQueryAnswerLargerThanOneMegabyteIsRefused()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(NoteRow));
        var notes = hotel.Storage.Table<NoteRow>();

        for (var id = 1; id <= 300; id++) {
            await notes.UpsertAsync(new() { Id = id, Room = 1, Text = new string('x', 5_000) });
        }

        var refused = await Assert.ThrowsAsync<PluginCallException>(() => notes.WhereAsync(row => row.Room, 1, 1_000).AsTask());

        Assert.Equal(CallError.Invalid, refused.Error);
        Assert.Equal("The rows of this query are larger than 1 MB. Ask for fewer rows.", refused.Message);
        Assert.Equal(200, (await notes.WhereAsync(row => row.Room, 1, 200)).Count);
        await Assert.ThrowsAsync<PluginCallException>(() => notes.GetManyAsync(Enumerable.Range(1, 300).Cast<object>()).AsTask());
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
    public async Task ATextKeyOrIndexWithoutMaxLengthStopsTheStart()
    {
        var key = await Assert.ThrowsAsync<InvalidOperationException>(() => Fake.Start<DemoPlugin>(typeof(NameRow)));
        var index = await Assert.ThrowsAsync<InvalidOperationException>(() => Fake.Start<DemoPlugin>(typeof(TagRow)));

        Assert.Equal("The text column `Name` of the table `names` is a key or has an index, so it can hold at most 191 characters.", key.Message);
        Assert.Equal("The text column `Tag` of the table `tags` is a key or has an index, so it can hold at most 191 characters.", index.Message);

        await using var hotel = await Fake.Start<DemoPlugin>(typeof(ShortNameRow));
        await hotel.Storage.Table<ShortNameRow>().UpsertAsync(new() { Name = new string('n', 191), Tag = "a" });
        Assert.Equal(1, await hotel.Storage.Table<ShortNameRow>().CountAsync());
    }

    [Fact]
    public async Task ATableWhoseRowIsWiderThanTheDatabaseAllowsStopsTheStart()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Fake.Start<DemoPlugin>(typeof(TooWideRow)));

        Assert.Equal("A row of the table `wide` needs 65537 bytes. The database allows 65535 bytes in one row, and a text column takes 4 bytes for each character. " +
                     "Make the text columns shorter.", error.Message);
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(WidestRow));
        await hotel.Storage.Table<WidestRow>().UpsertAsync(new() { Id = 1, Title = new string('a', 63), Body = new string('b', 16_000), Note = new string('c', 318) });
        Assert.Equal(1, await hotel.Storage.Table<WidestRow>().CountAsync());
    }

    [Fact]
    public async Task AKeyOrASearchValueThatDoesNotFitItsColumnIsRefused()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(ShortNameRow));
        var names = hotel.Storage.Table<ShortNameRow>();
        var tooLong = new string('n', 192);

        async Task Refused(Func<Task> query)
        {
            var error = await Assert.ThrowsAsync<PluginCallException>(query);
            Assert.Equal(CallError.Invalid, error.Error);
            Assert.EndsWith("of the table `short_names` is longer than 191 characters.", error.Message);
        }

        await Refused(() => names.GetAsync(tooLong).AsTask());
        await Refused(() => names.GetManyAsync([tooLong]).AsTask());
        await Refused(() => names.DeleteAsync(tooLong).AsTask());
        await Refused(() => names.WhereAsync(row => row.Tag, tooLong, 10).AsTask());
        await Refused(() => names.RangeAsync(row => row.Tag, "a", tooLong, 10).AsTask());

        // The emulator counts characters, so a text of emoji fits as well.
        var smiles = string.Concat(Enumerable.Repeat("\U0001F600", 191));
        await names.UpsertAsync(new() { Name = smiles, Tag = smiles });
        Assert.NotNull(await names.GetAsync(smiles));
        Assert.Single(await names.WhereAsync(row => row.Tag, smiles, 10));
    }

    [Fact]
    public async Task TableAndColumnNamesFollowTheRulesOfTheEmulator()
    {
        var twoTables = await Assert.ThrowsAsync<InvalidOperationException>(() => Fake.Start<DemoPlugin>(typeof(ScoreRow), typeof(SecondScoreRow)));
        var badName = await Assert.ThrowsAsync<InvalidOperationException>(() => Fake.Start<DemoPlugin>(typeof(OddColumnRow)));
        var twoColumns = await Assert.ThrowsAsync<InvalidOperationException>(() => Fake.Start<DemoPlugin>(typeof(TwiceRow)));

        Assert.Equal("The table `scores` is declared twice.", twoTables.Message);
        Assert.Equal("The column name `_hidden` of the table `odd` must have 1 to 48 letters, digits and underscores, and start with a letter.", badName.Message);
        Assert.Equal("The column `count` of the table `twice` is declared twice.", twoColumns.Message);
    }

    [Fact]
    public async Task APlayerDataRowThatNobodyChangedIsNotSaved()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(Progress), typeof(XpOnChat));
        var frank = await hotel.LoginAsync("Frank");
        var ann = await hotel.InLobby("Ann");
        await hotel.SayAsync(ann, "hi");

        await hotel.AdvanceAsync(TimeSpan.FromSeconds(5));
        await hotel.LogoutAsync(frank);

        Assert.Null(await hotel.Storage.Table<Progress>().GetAsync(frank.Id));
        Assert.Equal(1, await hotel.Storage.Table<Progress>().CountAsync());
    }

    [Fact]
    public async Task ASavedPlayerDataRowIsNotSavedAgainOverAWriteOfTheTable()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(Progress), typeof(XpOnChat));
        var ann = await hotel.InLobby("Ann");
        await hotel.SayAsync(ann, "hi");
        await hotel.AdvanceAsync(TimeSpan.FromSeconds(5));

        await hotel.Storage.Table<Progress>().UpsertAsync(new() { PlayerId = ann.Id, Xp = 100 });
        await hotel.AdvanceAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(100, (await hotel.Storage.Table<Progress>().GetAsync(ann.Id))!.Xp);
    }

    [Fact]
    public async Task ANewPlayerDataRowKeepsTheDefaultsOfItsClass()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(Level));

        var frank = await hotel.LoginAsync("Frank");

        Assert.Equal((1, "Newcomer"), (frank.Data<Level>().Number, frank.Data<Level>().Title));
        Assert.Equal(frank.Id, frank.Data<Level>().PlayerId);
    }

    [Fact]
    public async Task AWriteThroughTheOuterStorageIsNotPartOfTheTransaction()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(ScoreRow));
        var outer = hotel.Storage;

        await Assert.ThrowsAsync<InvalidOperationException>(() => outer.TransactionAsync(async inner =>
        {
            await outer.Table<ScoreRow>().UpsertAsync(new() { PlayerId = new(1), Points = 5 });
            await inner.Table<ScoreRow>().UpsertAsync(new() { PlayerId = new(2), Points = 5 });

            throw new InvalidOperationException("stop");
        }).AsTask());

        Assert.NotNull(await outer.Table<ScoreRow>().GetAsync(new PlayerId(1)));
        Assert.Null(await outer.Table<ScoreRow>().GetAsync(new PlayerId(2)));
    }

    [Fact]
    public async Task ATransactionThatEndsWellKeepsItsWritesAndTheOuterWrites()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(ScoreRow));
        var outer = hotel.Storage;
        await outer.Table<ScoreRow>().UpsertAsync(new() { PlayerId = new(3), Points = 1 });

        await outer.TransactionAsync(async inner =>
        {
            await outer.Table<ScoreRow>().UpsertAsync(new() { PlayerId = new(1), Points = 5 });
            await inner.Table<ScoreRow>().UpsertAsync(new() { PlayerId = new(2), Points = 6 });
            await inner.Table<ScoreRow>().DeleteAsync(new PlayerId(3));
        });

        Assert.Equal([1, 2], (await outer.Table<ScoreRow>().TopAsync(row => row.Points, 10)).Select(row => row.PlayerId.Value).Order());
    }

    [Fact]
    public async Task ARowThatAddMakesHasTheTimeDefaultOfTheDatabase()
    {
        await using var hotel = await Fake.Start<DemoPlugin>(typeof(VisitRow));
        var visits = hotel.Storage.Table<VisitRow>();

        await visits.AddAsync(row => row.Count, 1, new PlayerId(1));

        Assert.Equal(DateTime.UnixEpoch, (await visits.GetAsync(new PlayerId(1)))!.First);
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
