using System.Data;
using Microsoft.Extensions.Logging;
using Plus.Core;
using Plus.Plugin;

namespace Plus.HabboHotel.Campaigns;

public sealed class Campaigns : ICampaigns, IStartable, IDisposable
{
    // A timer cannot wait much longer than 49 days, so a far boundary is reached in steps.
    private static readonly TimeSpan LongestWait = TimeSpan.FromDays(1);

    private readonly ICampaignStore _store;
    private readonly ICampaignListener[] _listeners;
    private readonly TimeProvider _clock;
    private readonly ILogger<Campaigns> _logger;
    private readonly SemaphoreSlim _writer = new(1, 1);
    private readonly ITimer _boundary;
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
        await _writer.WaitAsync();

        try {
            await Publish(CampaignContent.None);
            _logger.LogInformation("Loaded {Count} campaigns.", Book.All.Count);
        }
        finally {
            _writer.Release();
        }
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
        Write(CampaignContent.None, () => Book.Find(code) is { } campaign && !MayDelete(campaign, actor)
            ? Task.FromResult(new CampaignEditResult(CampaignEditError.OwnedByPlugin, campaign))
            : _store.Delete(code, revision, Audit(actor, "delete"), _ => true));

    public Task<CampaignEditResult> EditContent(CampaignCode code, int revision, CampaignActor actor, CampaignContent kind,
        Func<Campaign, CampaignTransaction, Task<ContentWriteOutcome>> write) =>
        Write(kind, () => _store.Change(code, revision, Audit(actor, "content:" + kind.ToString().ToLowerInvariant()), null, write));

    public async Task<CampaignEditResult> Ensure(CampaignCode code, string name, CampaignWindow window, string owner)
    {
        var result = await Write(CampaignContent.None, () =>
            _store.Create(new(code, 0, name, window, CampaignPromo.None), owner, new(null, "ensure", owner, _clock.GetUtcNow())));

        return new CampaignEditResult(CampaignEditError.None, result.Campaign);
    }

    public bool LockLive(CampaignId? id, DateTimeOffset now, IDbConnection connection, IDbTransaction transaction) =>
        id is not { } campaignId || _store.LockLive(campaignId, now, connection, transaction);

    public void Dispose() => _boundary.Dispose();

    private async Task<CampaignEditResult> Write(CampaignContent kind, Func<Task<CampaignEditResult>> write)
    {
        await _writer.WaitAsync();

        try {
            var result = await write();

            if (result.Ok) {
                await Publish(kind);
            }

            return result;
        }
        finally {
            _writer.Release();
        }
    }

    private async Task Publish(CampaignContent kind)
    {
        var before = Book;
        var after = new CampaignBook(await _store.LoadAll());
        var now = _clock.GetUtcNow();
        Volatile.Write(ref _book, after);
        await Announce(new CampaignChange(before, after, CampaignBook.StatusChanges(before, _statusAt, after, now), CampaignBook.Edits(before, after), kind), now);
    }

    private async Task OnBoundary()
    {
        await _writer.WaitAsync();

        try {
            var book = Book;
            var now = _clock.GetUtcNow();
            await Announce(new CampaignChange(book, book, CampaignBook.StatusChanges(book, _statusAt, book, now), [], CampaignContent.None), now);
        }
        catch (Exception exception) {
            _logger.LogError(exception, "The campaign boundary timer failed.");
        }
        finally {
            _writer.Release();
        }
    }

    private async Task Announce(CampaignChange change, DateTimeOffset now)
    {
        _statusAt = now;
        Arm(now);

        if (change.StatusChanged.IsEmpty && change.Edited.IsEmpty && change.ContentChanged == CampaignContent.None) {
            return;
        }

        foreach (var code in change.StatusChanged) {
            _logger.LogInformation("Campaign {Code} is now {Status}.", code, change.After.Find(code)?.Window.StatusAt(now) ?? CampaignStatus.Off);
        }

        foreach (var listener in _listeners) {
            try {
                await listener.CampaignsChanged(change);
            }
            catch (Exception exception) {
                _logger.LogError(exception, "Campaign listener {Listener} failed.", listener.GetType().Name);
            }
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
        CampaignActor.Plugin plugin => new(null, action, Campaign.PluginOwner(plugin.PluginId), _clock.GetUtcNow()),
        _ => new(null, action, "rcon", _clock.GetUtcNow()),
    };

    private static bool MayDelete(Campaign campaign, CampaignActor actor) =>
        campaign.Owner == Campaign.HotelOwner || actor is CampaignActor.Plugin plugin && campaign.Owner == Campaign.PluginOwner(plugin.PluginId);
}
