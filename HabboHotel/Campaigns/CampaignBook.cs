using System.Collections.Immutable;

namespace Plus.HabboHotel.Campaigns;

/// <summary>All campaigns at one moment. It never changes; a change replaces the whole book.</summary>
public sealed class CampaignBook
{
    public static readonly CampaignBook Empty = new([]);

    public CampaignBook(IEnumerable<Campaign> campaigns) => throw new NotImplementedException();

    public ImmutableArray<Campaign> All => throw new NotImplementedException();

    public Campaign? Find(CampaignId id) => throw new NotImplementedException();

    public Campaign? Find(CampaignCode code) => throw new NotImplementedException();

    /// <summary>A null id is permanent content, which is always live.</summary>
    public bool IsLive(CampaignId? id, DateTimeOffset now) => throw new NotImplementedException();

    public DateTimeOffset? NextBoundaryAfter(DateTimeOffset now) => throw new NotImplementedException();

    /// <summary>Codes whose status differs between the two books. A missing campaign counts as Off.</summary>
    public static ImmutableArray<CampaignCode> StatusChanges(CampaignBook before, DateTimeOffset beforeAt, CampaignBook after, DateTimeOffset afterAt) =>
        throw new NotImplementedException();

    /// <summary>Codes that were added, removed or changed in any field.</summary>
    public static ImmutableArray<CampaignCode> Edits(CampaignBook before, CampaignBook after) => throw new NotImplementedException();
}
