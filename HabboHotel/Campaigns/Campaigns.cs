using System.Data;
using Microsoft.Extensions.Logging;
using Plus.Core;
using Plus.Plugin;

namespace Plus.HabboHotel.Campaigns;

public sealed class Campaigns : ICampaigns, IStartable, IDisposable
{
    // A timer cannot wait much longer than 49 days, so a far boundary is reached in steps.
    private static readonly TimeSpan LongestWait = TimeSpan.FromDays(1);

    // Listeners run after the writer lock is released, so a listener may write. A write made inside a listener
    // returns without waiting, and the running delivery tells its change after the current one, in order.
    private static readonly AsyncLocal<bool> InListener = new();

    // Content tables can change in SQL without the campaigns table, so a reload tells listeners that any content may have changed.
    private static readonly CampaignContent AnyContent = Enum.GetValues<CampaignContent>().Aggregate(CampaignContent.None, (all, kind) => all | kind);

    private readonly ICampaignStore _store;
    private readonly ICampaignListener[] _listeners;
    private readonly TimeProvider _clock;
    private readonly ILogger<Campaigns> _logger;
    private readonly SemaphoreSlim _writer = new(1, 1);
    private readonly Lock _pendingLock = new();
    private readonly Queue<(CampaignChange Change, TaskCompletionSource Told)> _pending = new();
    private readonly ITimer _boundary;
    private bool _telling;
    private CampaignBook _book = CampaignBook.Empty;
    private DateTimeOffset _statusAt;

    public Campaigns(ICampaignStore store, IEnumerable<ICampaignListener> listeners, TimeProvider clock, ILogger<Campaigns> logger)
    {
        _store = store;
        _listeners = listeners.ToArray();
        _clock = clock;
        _logger = logger;
        _boundary = clock.CreateTimer(_ => _ = OnBoundary(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public int StartOrder => 15;

    public CampaignBook Book => Volatile.Read(ref _book);

    public async Task Start()
    {
        await _writer.WaitAsync();

        try {
            var now = _clock.GetUtcNow();
            Volatile.Write(ref _book, new CampaignBook(await _store.LoadAll()));
            _statusAt = now;
            _logger.LogInformation("Loaded {Count} campaigns.", Book.All.Count);
            Arm(now);
        }
        catch (Exception exception) {
            _logger.LogError(exception, "Campaigns failed to load.");
        }
        finally {
            _writer.Release();
        }
    }

    public async Task Reload()
    {
        Task told;
        await _writer.WaitAsync();

        try {
            told = await Publish(AnyContent);
            _logger.LogInformation("Loaded {Count} campaigns.", Book.All.Count);
        }
        finally {
            _writer.Release();
        }

        await Tell(told);
    }

    public Task<CampaignEditResult> Save(CampaignScheduleEdit edit, CampaignActor actor)
    {
        if (!edit.Window.IsValid) {
            return Task.FromResult(new CampaignEditResult(CampaignEditError.InvalidWindow, null));
        }

        return Write(CampaignContent.None, () => edit.Revision == 0
            ? _store.Create(edit, Campaign.HotelOwner, Audit(actor, "create"))
            : _store.Change(edit.Code, edit.Revision, Audit(actor, "schedule"), edit, null));
    }

    public Task<CampaignEditResult> Delete(CampaignCode code, int revision, CampaignActor actor) =>
        Write(CampaignContent.None, () => _store.Delete(code, revision, Audit(actor, "delete"), stored => MayDelete(stored, actor)));

    public Task<CampaignEditResult> EditContent(CampaignCode code, int revision, CampaignActor actor, CampaignContent kind,
        Func<Campaign, CampaignTransaction, Task<ContentWriteOutcome>> write) =>
        Write(kind, () => _store.Change(code, revision, Audit(actor, "content:" + kind.ToString().ToLowerInvariant()), null, write));

    public async Task<CampaignEditResult> Ensure(CampaignCode code, string name, CampaignWindow window, string owner)
    {
        if (!window.IsValid) {
            return new CampaignEditResult(CampaignEditError.InvalidWindow, null);
        }

        var result = await Write(CampaignContent.None, () =>
            _store.Create(new(code, 0, name, window, CampaignPromo.None), owner, new(null, "ensure", owner, _clock.GetUtcNow())));

        return new CampaignEditResult(CampaignEditError.None, result.Campaign);
    }

    public bool LockLive(CampaignId? id, DateTimeOffset now, IDbConnection connection, IDbTransaction transaction) =>
        id is not { } campaignId || _store.LockLive(campaignId, now, connection, transaction);

    public void Dispose() => _boundary.Dispose();

    private async Task<CampaignEditResult> Write(CampaignContent kind, Func<Task<CampaignEditResult>> write)
    {
        CampaignEditResult result;
        var told = Task.CompletedTask;
        await _writer.WaitAsync();

        try {
            result = await write();

            if (result.Ok) {
                try {
                    told = await Publish(kind);
                }
                catch (Exception exception) {
                    // The write is stored. The old book stays until the next reload reads it.
                    _logger.LogError(exception, "Campaigns failed to reload after a stored write.");
                }
            }
        }
        finally {
            _writer.Release();
        }

        await Tell(told);

        return result;
    }

    private async Task<Task> Publish(CampaignContent kind)
    {
        var before = Book;
        var after = new CampaignBook(await _store.LoadAll());
        var now = _clock.GetUtcNow();
        Volatile.Write(ref _book, after);

        return Announce(new CampaignChange(before, after, CampaignBook.StatusChanges(before, _statusAt, after, now), CampaignBook.Edits(before, after), kind), now);
    }

    private async Task OnBoundary()
    {
        var told = Task.CompletedTask;
        await _writer.WaitAsync();

        try {
            var book = Book;
            var now = _clock.GetUtcNow();
            told = Announce(new CampaignChange(book, book, CampaignBook.StatusChanges(book, _statusAt, book, now), [], CampaignContent.None), now);
        }
        catch (Exception exception) {
            _logger.LogError(exception, "The campaign boundary timer failed.");
        }
        finally {
            _writer.Release();
        }

        await Tell(told);
    }

    private Task Announce(CampaignChange change, DateTimeOffset now)
    {
        _statusAt = now;
        Arm(now);

        if (change.StatusChanged.IsEmpty && change.Edited.IsEmpty && change.ContentChanged == CampaignContent.None) {
            return Task.CompletedTask;
        }

        foreach (var code in change.StatusChanged) {
            _logger.LogInformation("Campaign {Code} is now {Status}.", code, change.After.Find(code)?.Window.StatusAt(now) ?? CampaignStatus.Off);
        }

        var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (_pendingLock) {
            _pending.Enqueue((change, told));
        }

        return told.Task;
    }

    private async Task Tell(Task told)
    {
        bool deliver;

        lock (_pendingLock) {
            deliver = !_telling && _pending.Count > 0;
            _telling |= deliver;
        }

        if (deliver) {
            await TellPending();
        }
        else if (!InListener.Value) {
            await told;
        }
    }

    private async Task TellPending()
    {
        InListener.Value = true;

        while (true) {
            (CampaignChange Change, TaskCompletionSource Told) next;

            lock (_pendingLock) {
                if (!_pending.TryDequeue(out next)) {
                    _telling = false;

                    return;
                }
            }

            foreach (var listener in _listeners) {
                try {
                    await listener.CampaignsChanged(next.Change);
                }
                catch (Exception exception) {
                    _logger.LogError(exception, "Campaign listener {Listener} failed.", listener.GetType().Name);
                }
            }

            next.Told.SetResult();
        }
    }

    private void Arm(DateTimeOffset now)
    {
        var wait = Book.NextBoundaryAfter(now) is { } next ? next - now < LongestWait ? next - now : LongestWait : Timeout.InfiniteTimeSpan;
        _boundary.Change(wait, Timeout.InfiniteTimeSpan);
    }

    private CampaignAudit Audit(CampaignActor actor, string action) => actor switch
    {
        CampaignActor.Staff staff => new(staff.UserId, action, staff.Name, _clock.GetUtcNow()),
        CampaignActor.Plugin plugin => new(plugin.StaffUserId, action, Campaign.PluginOwner(plugin.PluginId), _clock.GetUtcNow()),
        _ => new(null, action, "rcon", _clock.GetUtcNow()),
    };

    private static bool MayDelete(Campaign campaign, CampaignActor actor) =>
        campaign.Owner == Campaign.HotelOwner || actor is CampaignActor.Plugin plugin && campaign.Owner == Campaign.PluginOwner(plugin.PluginId);
}
