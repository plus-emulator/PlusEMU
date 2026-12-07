using System.Collections.Immutable;
using System.Data;
using Plus.Plugin;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Campaigns;

public interface ICampaigns
{
    CampaignBook Book { get; }

    Task<CampaignEditResult> Save(CampaignScheduleEdit edit, CampaignActor actor);

    Task<CampaignEditResult> Delete(CampaignCode code, int revision, CampaignActor actor);

    Task<CampaignEditResult> EditContent(CampaignCode code, int revision, CampaignActor actor, CampaignContent kind,
        Func<Campaign, CampaignTransaction, Task<ContentWriteOutcome>> write);

    /// <summary>Creates the campaign when the code is free. An existing campaign is returned unchanged.</summary>
    Task<CampaignEditResult> Ensure(CampaignCode code, string name, CampaignWindow window, string owner);

    /// <summary>Locks the row for share in the caller's transaction, so a staff save waits for the claim.</summary>
    bool LockLive(CampaignId? id, DateTimeOffset now, IDbConnection connection, IDbTransaction transaction);

    Task Reload();
}

[Singleton]
public interface ICampaignListener
{
    /// <summary>Runs outside the write lock, once per change and in change order. A write made here is told after this change.</summary>
    Task CampaignsChanged(CampaignChange change);
}

public sealed record CampaignChange(
    CampaignBook Before,
    CampaignBook After,
    ImmutableArray<CampaignCode> StatusChanged,
    ImmutableArray<CampaignCode> Edited,
    CampaignContent ContentChanged)
{
    public bool Affects(CampaignContent kind) =>
        (ContentChanged & kind) != 0 || StatusChanged.Concat(Edited).Any(code => Holds(Before, code, kind) || Holds(After, code, kind));

    private static bool Holds(CampaignBook book, CampaignCode code, CampaignContent kind) => ((book.Find(code)?.Contents ?? CampaignContent.None) & kind) != 0;
}

public abstract record CampaignActor
{
    public sealed record Staff(int UserId, string Name) : CampaignActor;

    public sealed record Rcon : CampaignActor;

    public sealed record Plugin(string PluginId, int? StaffUserId) : CampaignActor;
}

public sealed record CampaignScheduleEdit(CampaignCode Code, int Revision, string Name, CampaignWindow Window, CampaignPromo Promo);

public enum CampaignEditError
{
    None,
    NotFound,
    Conflict,
    InvalidWindow,
    CodeTaken,
    OwnedByPlugin,
    ContentInvalid,
}

public sealed record CampaignEditResult(CampaignEditError Error, Campaign? Campaign, string Detail = "")
{
    public bool Ok => Error == CampaignEditError.None;
}

public sealed record ContentWriteOutcome(bool Ok, string Detail = "");

public sealed record CampaignTransaction(IDbConnection Connection, IDbTransaction Transaction);
