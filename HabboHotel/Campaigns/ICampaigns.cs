using System.Collections.Immutable;
using System.Data;
using Plus.Plugin;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Campaigns;

public interface ICampaigns
{
    /// <summary>Read it once per operation and use that one copy.</summary>
    CampaignBook Book { get; }

    /// <summary>Changes the schedule and promo. Revision 0 creates a hotel campaign.</summary>
    Task<CampaignEditResult> Save(CampaignScheduleEdit edit, CampaignActor actor);

    /// <summary>Refused when a plugin owns the campaign and the actor is not that plugin.</summary>
    Task<CampaignEditResult> Delete(CampaignCode code, int revision, CampaignActor actor);

    /// <summary>The one gate for content editors. The write runs in the transaction that checks and bumps the revision.</summary>
    Task<CampaignEditResult> EditContent(CampaignCode code, int revision, CampaignActor actor, CampaignContent kind,
        Func<Campaign, CampaignTransaction, Task<ContentWriteOutcome>> write);

    /// <summary>Creates the campaign when the code is free. It never changes an existing one.</summary>
    Task<Campaign> Ensure(CampaignCode code, string name, CampaignWindow window, string owner);

    /// <summary>
    /// Locks the campaign row for share inside a claim transaction and answers from the locked row,
    /// so a claim and a staff save never interleave.
    /// </summary>
    bool LockLive(CampaignId? id, DateTimeOffset now, IDbConnection connection, IDbTransaction transaction);

    Task Reload();
}

/// <summary>Runs after the new book is visible, one change at a time. A listener must not write campaigns.</summary>
[Singleton]
public interface ICampaignListener
{
    Task CampaignsChanged(CampaignChange change);
}

public sealed record CampaignChange(
    CampaignBook Before,
    CampaignBook After,
    ImmutableArray<CampaignCode> StatusChanged,
    ImmutableArray<CampaignCode> Edited,
    CampaignContent ContentChanged)
{
    /// <summary>True when content of this kind was written, or a changed campaign holds it.</summary>
    public bool Affects(CampaignContent kind) => throw new NotImplementedException();
}

public abstract record CampaignActor
{
    public sealed record Staff(int UserId, string Name) : CampaignActor;

    public sealed record Rcon : CampaignActor;

    public sealed record Plugin(string PluginId) : CampaignActor;
}

/// <summary>A parsed schedule edit. Every time is UTC.</summary>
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

/// <summary>On a conflict the campaign is the stored one, so the caller sees who saved first.</summary>
public sealed record CampaignEditResult(CampaignEditError Error, Campaign? Campaign, string Detail = "")
{
    public bool Ok => Error == CampaignEditError.None;
}

public sealed record ContentWriteOutcome(bool Ok, string Detail = "");

public sealed record CampaignTransaction(IDbConnection Connection, IDbTransaction Transaction);
