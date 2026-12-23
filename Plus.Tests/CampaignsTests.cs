using System.Collections.Immutable;
using System.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Plus.HabboHotel.Campaigns;
using Plus.Plugin;
using Xunit;

namespace Plus.Tests;

public sealed class CampaignsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
    private static readonly CampaignActor Alice = new CampaignActor.Staff(5, "Alice");

    [Theory]
    [InlineData("habboween2026", true)]
    [InlineData("dec26_games", true)]
    [InlineData("a", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("Habboween", false)]
    [InlineData("xmas-2012", false)]
    [InlineData("xmas 2012", false)]
    public void ACodeIsLowercaseLettersDigitsAndUnderscores(string? text, bool valid)
    {
        Assert.Equal(valid, CampaignCode.TryParse(text, out var code));

        if (valid) {
            Assert.Equal(text, code.Value);
        }
    }

    [Fact]
    public void ACodeHasAtMost64Characters()
    {
        Assert.True(CampaignCode.TryParse(new string('a', 64), out _));
        Assert.False(CampaignCode.TryParse(new string('a', 65), out _));
    }

    [Fact]
    public void TheBookFindsCampaignsByIdAndCodeAndAnswersLiveness()
    {
        var live = Row(1, "habboween2026", new(true, null, null));
        var off = Row(2, "xmas2012", new(false, null, null));
        var book = new CampaignBook([live, off]);

        Assert.Equal([live, off], book.All);
        Assert.Same(live, book.Find(new CampaignId(1)));
        Assert.Same(off, book.Find(Code("xmas2012")));
        Assert.Null(book.Find(new CampaignId(3)));
        Assert.Null(book.Find(Code("missing")));
        Assert.True(book.IsLive(new CampaignId(1), Now));
        Assert.False(book.IsLive(new CampaignId(2), Now));
        Assert.False(book.IsLive(new CampaignId(3), Now));
        Assert.True(book.IsLive(null, Now));
    }

    [Fact]
    public void TheBooksNextBoundaryIsTheEarliestOfAllCampaigns()
    {
        var book = new CampaignBook([
            Row(1, "late", new(true, Now.AddDays(2), null)),
            Row(2, "soon", new(true, null, Now.AddHours(1))),
            Row(3, "off", new(false, Now.AddMinutes(1), null)),
        ]);

        Assert.Equal(Now.AddHours(1), book.NextBoundaryAfter(Now));
        Assert.Equal(Now.AddDays(2), book.NextBoundaryAfter(Now.AddHours(1)));
        Assert.Null(book.NextBoundaryAfter(Now.AddDays(2)));
        Assert.Null(CampaignBook.Empty.NextBoundaryAfter(Now));
    }

    [Fact]
    public void StatusChangesAndEditsCompareTwoBooks()
    {
        var starting = Row(1, "starting", new(true, Now.AddMinutes(1), null));
        var renamed = Row(2, "renamed", new(true, null, null));
        var removed = Row(3, "removed", new(true, null, null));
        var before = new CampaignBook([starting, renamed, removed]);
        var after = new CampaignBook([starting, renamed with { Name = "New name", Revision = 2 }, Row(4, "added", new(false, null, null))]);

        Assert.Equal(["removed"], Codes(CampaignBook.StatusChanges(before, Now, after, Now)));
        Assert.Equal(["removed", "starting"], Codes(CampaignBook.StatusChanges(before, Now, after, Now.AddMinutes(1))));
        Assert.Equal(["added", "removed", "renamed"], Codes(CampaignBook.Edits(before, after)));
        Assert.Empty(CampaignBook.Edits(before, before));
    }

    [Fact]
    public void AChangeAffectsAKindWhenItWasWrittenOrAChangedCampaignHoldsIt()
    {
        var track = Row(1, "habboween2026", new(true, null, null)) with { Contents = CampaignContent.RewardTrack };
        var book = new CampaignBook([track]);

        var edited = new CampaignChange(book, book, [], [track.Code], CampaignContent.None);
        Assert.True(edited.Affects(CampaignContent.RewardTrack));
        Assert.False(edited.Affects(CampaignContent.Quests));

        var removed = new CampaignChange(book, CampaignBook.Empty, [track.Code], [track.Code], CampaignContent.None);
        Assert.True(removed.Affects(CampaignContent.RewardTrack));

        var written = new CampaignChange(book, book, [], [track.Code], CampaignContent.Quests);
        Assert.True(written.Affects(CampaignContent.Quests));

        var untouched = new CampaignChange(book, book, [], [], CampaignContent.None);
        Assert.False(untouched.Affects(CampaignContent.RewardTrack));
    }

    [Fact]
    public async Task StartLoadsTheBook()
    {
        var (campaigns, store, _, _) = Hotel(Row(1, "habboween2026", new(true, null, null)));

        Assert.Same(CampaignBook.Empty, campaigns.Book);
        await campaigns.Start();

        Assert.Equal(["habboween2026"], Codes(campaigns.Book.All.Select(campaign => campaign.Code)));
        Assert.Empty(store.Audits);
    }

    [Fact]
    public async Task AFailedLoadStopsTheStart()
    {
        var (campaigns, store, _, _) = Hotel(Row(1, "habboween2026", new(true, null, null)));
        store.FailLoad = true;

        await Assert.ThrowsAsync<InvalidOperationException>(campaigns.Start);

        store.FailLoad = false;
        await campaigns.Start();
        Assert.Single(campaigns.Book.All);
    }

    [Fact]
    public async Task AStaleRevisionIsAConflictThatChangesNothing()
    {
        var stored = Row(1, "habboween2026", new(true, null, null)) with { Revision = 4, UpdatedBy = 9 };
        var (campaigns, store, listener, _) = Hotel(stored);
        await campaigns.Start();

        var result = await campaigns.Save(Edit("habboween2026", 3, new(false, null, null)), Alice);

        Assert.Equal(CampaignEditError.Conflict, result.Error);
        Assert.Equal(stored, result.Campaign);
        Assert.Equal(stored, Assert.Single(campaigns.Book.All));
        Assert.Empty(store.Audits);
        Assert.Empty(listener.Changes);
    }

    [Fact]
    public async Task EveryWriteWritesOneAuditRowAndTellsTheListenersOnce()
    {
        var (campaigns, store, listener, _) = Hotel(Row(1, "battlepass_s1", new(true, null, null)) with { Owner = "plugin:battlepass" });
        await campaigns.Start();

        var created = await campaigns.Save(Edit("xmas2026", 0, new(false, Now.AddDays(1), Now.AddDays(30))), Alice);
        Assert.True(created.Ok);
        Assert.Equal(("create", 5, "xmas2026"), Last(store));
        Assert.Equal(["xmas2026"], Codes(Assert.Single(listener.Changes).Edited));
        Assert.Equal(created.Campaign, campaigns.Book.Find(Code("xmas2026")));

        var saved = await campaigns.Save(Edit("xmas2026", created.Campaign!.Revision, new(true, Now.AddDays(1), Now.AddDays(30))), Alice);
        Assert.True(saved.Ok);
        Assert.Equal(("schedule", 5, "xmas2026"), Last(store));
        Assert.Equal(2, listener.Changes.Count);
        Assert.True(campaigns.Book.Find(Code("xmas2026"))!.Window.Enabled);

        var content = await campaigns.EditContent(Code("xmas2026"), saved.Campaign!.Revision, new CampaignActor.Plugin("campaigns", null), CampaignContent.Quests,
            (_, _) => Task.FromResult(new ContentWriteOutcome(true)));
        Assert.True(content.Ok);
        Assert.Equal(("content:quests", (int?)null, "xmas2026"), Last(store));
        Assert.Equal(CampaignContent.Quests, listener.Changes[^1].ContentChanged);

        var ensured = (await campaigns.Ensure(Code("battlepass_s2"), "Season 2", new(true, Now, Now.AddDays(60)), "plugin:battlepass")).Campaign!;
        Assert.Equal("plugin:battlepass", ensured.Owner);
        Assert.Equal(("ensure", (int?)null, "battlepass_s2"), Last(store));
        Assert.Equal(4, listener.Changes.Count);

        var deleted = await campaigns.Delete(Code("xmas2026"), content.Campaign!.Revision, new CampaignActor.Rcon());
        Assert.True(deleted.Ok);
        Assert.Equal(("delete", (int?)null, "xmas2026"), Last(store));
        Assert.Null(campaigns.Book.Find(Code("xmas2026")));
        Assert.Equal(5, listener.Changes.Count);
        Assert.Equal(5, store.Audits.Count);
    }

    [Fact]
    public async Task EnsureNeverChangesAnExistingCampaign()
    {
        var existing = Row(1, "battlepass_s1", new(true, null, null)) with { Owner = "plugin:battlepass", Name = "Season 1" };
        var (campaigns, store, listener, _) = Hotel(existing);
        await campaigns.Start();

        var ensured = await campaigns.Ensure(Code("battlepass_s1"), "Renamed", new(false, Now, Now.AddDays(1)), "plugin:battlepass");

        Assert.Equal((CampaignEditError.None, existing), (ensured.Error, ensured.Campaign));
        Assert.Equal(existing, Assert.Single(campaigns.Book.All));
        Assert.Empty(store.Audits);
        Assert.Empty(listener.Changes);
    }

    [Fact]
    public async Task OnlyTheOwningPluginDeletesAPluginCampaign()
    {
        var (campaigns, store, listener, _) = Hotel(Row(1, "battlepass_s1", new(true, null, null)) with { Owner = "plugin:battlepass" });
        await campaigns.Start();

        Assert.Equal(CampaignEditError.OwnedByPlugin, (await campaigns.Delete(Code("battlepass_s1"), 1, Alice)).Error);
        Assert.Equal(CampaignEditError.OwnedByPlugin, (await campaigns.Delete(Code("battlepass_s1"), 1, new CampaignActor.Plugin("campaigns", null))).Error);
        Assert.Empty(store.Audits);
        Assert.Empty(listener.Changes);

        Assert.True((await campaigns.Delete(Code("battlepass_s1"), 1, new CampaignActor.Plugin("battlepass", null))).Ok);
        Assert.Empty(campaigns.Book.All);
    }

    [Fact]
    public async Task AWindowThatEndsBeforeItStartsIsRefused()
    {
        var (campaigns, store, listener, _) = Hotel();
        await campaigns.Start();

        var result = await campaigns.Save(Edit("xmas2026", 0, new(true, Now, Now.AddDays(-1))), Alice);

        Assert.Equal(CampaignEditError.InvalidWindow, result.Error);
        Assert.Empty(campaigns.Book.All);
        Assert.Empty(store.Audits);
        Assert.Empty(listener.Changes);
    }

    [Fact]
    public async Task AFailedContentWriteIsRefusedAndTellsNobody()
    {
        var (campaigns, store, listener, _) = Hotel(Row(1, "dec26_games", new(true, null, null)));
        await campaigns.Start();

        var result = await campaigns.EditContent(Code("dec26_games"), 1, Alice, CampaignContent.Quests,
            (_, _) => Task.FromResult(new ContentWriteOutcome(false, "The quest closes before it opens.")));

        Assert.Equal(CampaignEditError.ContentInvalid, result.Error);
        Assert.Equal("The quest closes before it opens.", result.Detail);
        Assert.Equal(1, Assert.Single(campaigns.Book.All).Revision);
        Assert.Empty(store.Audits);
        Assert.Empty(listener.Changes);
    }

    [Fact]
    public async Task TheTimerPublishesAStartLikeAStaffEdit()
    {
        var (campaigns, _, listener, clock) = Hotel(Row(1, "xmas2026", new(true, Now.AddSeconds(60), null)));
        await campaigns.Start();

        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Empty(listener.Changes);

        clock.Advance(TimeSpan.FromSeconds(1));
        var change = await listener.Next();

        Assert.Equal(["xmas2026"], Codes(change.StatusChanged));
        Assert.Empty(change.Edited);
        Assert.True(change.After.IsLive(new CampaignId(1), clock.GetUtcNow()));
    }

    [Fact]
    public async Task TheTimerPublishesAnEndAndThenStaysQuiet()
    {
        var (campaigns, _, listener, clock) = Hotel(Row(1, "habboween2026", new(true, null, Now.AddSeconds(60))));
        await campaigns.Start();

        clock.Advance(TimeSpan.FromSeconds(60));
        var change = await listener.Next();

        Assert.Equal(["habboween2026"], Codes(change.StatusChanged));
        Assert.Equal(CampaignStatus.Ended, change.After.Find(new CampaignId(1))!.Window.StatusAt(clock.GetUtcNow()));

        clock.Advance(TimeSpan.FromDays(400));
        Assert.Single(listener.Changes);
    }

    [Fact]
    public async Task TheTimerFollowsAnEditAndABoundaryFarAhead()
    {
        var (campaigns, _, listener, clock) = Hotel(Row(1, "xmas2026", new(true, Now.AddDays(90), null)));
        await campaigns.Start();

        clock.Advance(TimeSpan.FromDays(90));
        Assert.Equal(["xmas2026"], Codes((await listener.Next()).StatusChanged));

        var saved = await campaigns.Save(Edit("xmas2026", 1, new(true, Now.AddDays(90), clock.GetUtcNow().AddSeconds(30))), Alice);
        Assert.True(saved.Ok);
        Assert.Equal(["xmas2026"], Codes((await listener.Next()).Edited));

        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(["xmas2026"], Codes((await listener.Next()).StatusChanged));
    }

    [Fact]
    public async Task ReloadPublishesWhatChangedInTheTable()
    {
        var (campaigns, store, listener, _) = Hotel(Row(1, "habboween2026", new(true, null, null)));
        await campaigns.Start();

        store.Rows[0] = store.Rows[0] with { Window = new(false, null, null), Revision = 2 };
        await campaigns.Reload();

        var change = Assert.Single(listener.Changes);
        Assert.Equal(["habboween2026"], Codes(change.StatusChanged));
        Assert.Equal(["habboween2026"], Codes(change.Edited));
        Assert.False(campaigns.Book.IsLive(new CampaignId(1), Now));

        await campaigns.Reload();
        var unchanged = listener.Changes[^1];
        Assert.Equal(2, listener.Changes.Count);
        Assert.Empty(unchanged.StatusChanged);
        Assert.Empty(unchanged.Edited);
        Assert.True(unchanged.Affects(CampaignContent.RewardTrack));
        Assert.True(unchanged.Affects(CampaignContent.Quests | CampaignContent.Calendar | CampaignContent.Plugin));
    }

    [Fact]
    public async Task AFailingListenerDoesNotStopTheOthers()
    {
        var store = new MemoryStore([]);
        var after = new RecordingListener();
        var campaigns = new Campaigns(store, [new FailingListener(), after], new FakeTimeProvider(Now), NullLogger<Campaigns>.Instance);
        await campaigns.Start();

        Assert.True((await campaigns.Save(Edit("xmas2026", 0, new(false, null, null)), Alice)).Ok);

        Assert.Single(after.Changes);
    }

    [Fact]
    public async Task AListenerMayWriteAndEveryListenerHearsTheChangesInOrder()
    {
        var store = new MemoryStore([]);
        var writer = new WritingListener();
        var recorder = new RecordingListener();
        var campaigns = new Campaigns(store, [writer, recorder], new FakeTimeProvider(Now), NullLogger<Campaigns>.Instance);
        writer.Campaigns = campaigns;
        await campaigns.Start();

        var saved = await campaigns.Save(Edit("xmas2026", 0, new(false, null, null)), Alice).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(saved.Ok);
        Assert.True((await writer.Written!.WaitAsync(TimeSpan.FromSeconds(5))).Ok);
        Assert.Equal([["xmas2026"], ["xmas2026_promo"]], recorder.Changes.Select(change => Codes(change.Edited)));
        Assert.Equal(2, writer.Heard);
        Assert.NotNull(campaigns.Book.Find(Code("xmas2026_promo")));
    }

    [Fact]
    public async Task APluginWriteRecordsTheStaffUserWhoAskedForIt()
    {
        var (campaigns, store, _, _) = Hotel(Row(1, "dec26_games", new(true, null, null)));
        await campaigns.Start();

        var result = await campaigns.EditContent(Code("dec26_games"), 1, new CampaignActor.Plugin("campaigns", 7), CampaignContent.Quests,
            (_, _) => Task.FromResult(new ContentWriteOutcome(true)));

        Assert.True(result.Ok);
        Assert.Equal(("content:quests", (int?)7, "dec26_games"), Last(store));
        Assert.Equal(7, campaigns.Book.Find(Code("dec26_games"))!.UpdatedBy);
    }

    [Fact]
    public async Task EnsureRefusesAWindowThatEndsBeforeItStarts()
    {
        var (campaigns, store, listener, _) = Hotel();
        await campaigns.Start();

        var result = await campaigns.Ensure(Code("battlepass_s2"), "Season 2", new(true, Now, Now.AddDays(-1)), "plugin:battlepass");

        Assert.Equal((CampaignEditError.InvalidWindow, (Campaign?)null), (result.Error, result.Campaign));
        Assert.Empty(store.Rows);
        Assert.Empty(store.Audits);
        Assert.Empty(listener.Changes);
    }

    [Fact]
    public async Task AStoredWriteStaysASuccessWhenTheBookCannotReload()
    {
        var (campaigns, store, listener, _) = Hotel(Row(1, "habboween2026", new(true, null, null)));
        await campaigns.Start();
        var before = campaigns.Book;

        store.FailLoad = true;
        var result = await campaigns.Save(Edit("xmas2026", 0, new(false, null, null)), Alice);

        Assert.True(result.Ok);
        Assert.Equal("xmas2026", result.Campaign!.Code.Value);
        Assert.Same(before, campaigns.Book);
        Assert.Empty(listener.Changes);

        store.FailLoad = false;
        await campaigns.Reload();

        Assert.NotNull(campaigns.Book.Find(Code("xmas2026")));
        Assert.Equal(["xmas2026"], Codes(Assert.Single(listener.Changes).Edited));
    }

    [Fact]
    public async Task DeleteAsksTheStoredOwnerNotTheBook()
    {
        var (campaigns, store, listener, _) = Hotel(
            Row(1, "battlepass_s1", new(true, null, null)),
            Row(2, "xmas2026", new(true, null, null)) with { Owner = "plugin:battlepass" });
        await campaigns.Start();

        store.Rows[0] = store.Rows[0] with { Owner = "plugin:battlepass" };
        store.Rows[1] = store.Rows[1] with { Owner = Campaign.HotelOwner };

        Assert.Equal(CampaignEditError.OwnedByPlugin, (await campaigns.Delete(Code("battlepass_s1"), 1, Alice)).Error);
        Assert.Empty(store.Audits);
        Assert.Empty(listener.Changes);

        Assert.True((await campaigns.Delete(Code("xmas2026"), 1, Alice)).Ok);
        Assert.Equal(["battlepass_s1"], Codes(campaigns.Book.All.Select(campaign => campaign.Code)));
    }

    [Fact]
    public async Task LockLiveTrustsPermanentContentAndAsksTheStoreForCampaigns()
    {
        var (campaigns, store, _, _) = Hotel(Row(1, "habboween2026", new(true, null, null)));
        await campaigns.Start();

        Assert.True(campaigns.LockLive(null, Now, null!, null!));
        Assert.Empty(store.Locks);

        store.Live = false;
        Assert.False(campaigns.LockLive(new CampaignId(1), Now, null!, null!));
        Assert.Equal([new CampaignId(1)], store.Locks);
    }

    private static (Campaigns Campaigns, MemoryStore Store, RecordingListener Listener, FakeTimeProvider Clock) Hotel(params Campaign[] rows)
    {
        var store = new MemoryStore(rows);
        var listener = new RecordingListener();
        var clock = new FakeTimeProvider(Now);

        return (new Campaigns(store, [listener], clock, NullLogger<Campaigns>.Instance), store, listener, clock);
    }

    private static CampaignScheduleEdit Edit(string code, int revision, CampaignWindow window) =>
        new(Code(code), revision, code, window, CampaignPromo.None);

    private static (string Action, int? UserId, string Code) Last(MemoryStore store) => store.Audits[^1];

    private static Campaign Row(int id, string code, CampaignWindow window) =>
        new(new CampaignId(id), Code(code), code, Campaign.HotelOwner, window, CampaignPromo.None, CampaignContent.None, 1, null, Now.AddDays(-1));

    private static CampaignCode Code(string text) => CampaignCode.TryParse(text, out var code) ? code : throw new ArgumentException(text);

    private static string[] Codes(IEnumerable<CampaignCode> codes) => codes.Select(code => code.Value).Order(StringComparer.Ordinal).ToArray();

    private sealed class RecordingListener : ICampaignListener
    {
        private readonly SemaphoreSlim _arrived = new(0);
        private int _taken;

        public List<CampaignChange> Changes { get; } = [];

        public Task CampaignsChanged(CampaignChange change)
        {
            Changes.Add(change);
            _arrived.Release();

            return Task.CompletedTask;
        }

        public async Task<CampaignChange> Next()
        {
            Assert.True(await _arrived.WaitAsync(TimeSpan.FromSeconds(5)), "a change reached the listener");

            return Changes[_taken++];
        }
    }

    private sealed class WritingListener : ICampaignListener
    {
        public Campaigns? Campaigns { get; set; }
        public Task<CampaignEditResult>? Written { get; private set; }
        public int Heard { get; private set; }

        public async Task CampaignsChanged(CampaignChange change)
        {
            Heard++;

            if (change.Edited.Any(code => code.Value == "xmas2026")) {
                Written = Campaigns!.Save(Edit("xmas2026_promo", 0, new(false, null, null)), Alice);
                await Written;
            }
        }
    }

    private sealed class FailingListener : ICampaignListener
    {
        public Task CampaignsChanged(CampaignChange change) => throw new InvalidOperationException("listener failed");
    }

    private sealed class MemoryStore(IEnumerable<Campaign> rows) : ICampaignStore
    {
        public List<Campaign> Rows { get; } = rows.ToList();
        public List<(string Action, int? UserId, string Code)> Audits { get; } = [];
        public List<CampaignId> Locks { get; } = [];
        public bool Live { get; set; } = true;
        public bool FailLoad { get; set; }

        public Task<IReadOnlyList<Campaign>> LoadAll() => FailLoad
            ? throw new InvalidOperationException("The database is gone.")
            : Task.FromResult<IReadOnlyList<Campaign>>(Rows.ToArray());

        public Task<CampaignEditResult> Create(CampaignScheduleEdit edit, string owner, CampaignAudit audit)
        {
            if (Rows.FirstOrDefault(row => row.Code == edit.Code) is { } taken) {
                return Task.FromResult(new CampaignEditResult(CampaignEditError.CodeTaken, taken));
            }

            var created = new Campaign(new CampaignId(Rows.Count == 0 ? 1 : Rows.Max(row => row.Id.Value) + 1), edit.Code, edit.Name, owner, edit.Window, edit.Promo,
                CampaignContent.None, 1, audit.UserId, audit.At);
            Rows.Add(created);
            Audits.Add((audit.Action, audit.UserId, edit.Code.Value));

            return Task.FromResult(new CampaignEditResult(CampaignEditError.None, created));
        }

        public async Task<CampaignEditResult> Change(CampaignCode code, int revision, CampaignAudit audit, CampaignScheduleEdit? schedule,
            Func<Campaign, CampaignTransaction, Task<ContentWriteOutcome>>? content)
        {
            var index = Rows.FindIndex(row => row.Code == code);

            if (index < 0) {
                return new(CampaignEditError.NotFound, null);
            }

            if (Rows[index].Revision != revision) {
                return new(CampaignEditError.Conflict, Rows[index]);
            }

            if (content != null && await content(Rows[index], null!) is { Ok: false } refused) {
                return new(CampaignEditError.ContentInvalid, Rows[index], refused.Detail);
            }

            var changed = Rows[index] with { Revision = revision + 1, UpdatedBy = audit.UserId, UpdatedAt = audit.At };

            if (schedule != null) {
                changed = changed with { Name = schedule.Name, Window = schedule.Window, Promo = schedule.Promo };
            }

            Rows[index] = changed;
            Audits.Add((audit.Action, audit.UserId, code.Value));

            return new(CampaignEditError.None, changed);
        }

        public Task<CampaignEditResult> Delete(CampaignCode code, int revision, CampaignAudit audit, Func<Campaign, bool> mayDelete)
        {
            var row = Rows.FirstOrDefault(row => row.Code == code);

            if (row != null && !mayDelete(row)) {
                return Task.FromResult(new CampaignEditResult(CampaignEditError.OwnedByPlugin, row));
            }

            if (row == null || row.Revision != revision) {
                return Task.FromResult(new CampaignEditResult(row == null ? CampaignEditError.NotFound : CampaignEditError.Conflict, row));
            }

            Rows.Remove(row);
            Audits.Add((audit.Action, audit.UserId, code.Value));

            return Task.FromResult(new CampaignEditResult(CampaignEditError.None, row));
        }

        public bool LockLive(CampaignId id, DateTimeOffset now, IDbConnection connection, IDbTransaction transaction)
        {
            Locks.Add(id);

            return Live;
        }
    }
}
