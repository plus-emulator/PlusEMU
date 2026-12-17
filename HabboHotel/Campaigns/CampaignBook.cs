using System.Collections.Frozen;
using System.Collections.Immutable;
using Plus.Plugin;

namespace Plus.HabboHotel.Campaigns;

public sealed class CampaignBook
{
    public static readonly CampaignBook Empty = new([]);

    private readonly FrozenDictionary<CampaignId, Campaign> _byId;
    private readonly FrozenDictionary<CampaignCode, Campaign> _byCode;

    public CampaignBook(IEnumerable<Campaign> campaigns)
    {
        All = campaigns.ToImmutableArray();
        _byId = All.ToDictionary(campaign => campaign.Id).ToFrozenDictionary();
        _byCode = All.ToDictionary(campaign => campaign.Code).ToFrozenDictionary();
    }

    public IReadOnlyList<Campaign> All { get; }

    public Campaign? Find(CampaignId id) => _byId.GetValueOrDefault(id);

    public Campaign? Find(CampaignCode code) => _byCode.GetValueOrDefault(code);

    public bool IsLive(CampaignId? id, DateTimeOffset now) =>
        id is not { } campaignId || _byId.TryGetValue(campaignId, out var campaign) && campaign.Window.StatusAt(now) == CampaignStatus.Live;

    public DateTimeOffset? NextBoundaryAfter(DateTimeOffset now) => All.Select(campaign => campaign.Window.NextBoundaryAfter(now)).Min();

    public static ImmutableArray<CampaignCode> StatusChanges(CampaignBook before, DateTimeOffset beforeAt, CampaignBook after, DateTimeOffset afterAt) =>
        [.. Codes(before, after).Where(code => Status(before, code, beforeAt) != Status(after, code, afterAt))];

    public static ImmutableArray<CampaignCode> Edits(CampaignBook before, CampaignBook after) =>
        [.. Codes(before, after).Where(code => before.Find(code) != after.Find(code))];

    private static IEnumerable<CampaignCode> Codes(CampaignBook before, CampaignBook after) =>
        before.All.Select(campaign => campaign.Code).Union(after.All.Select(campaign => campaign.Code));

    private static CampaignStatus Status(CampaignBook book, CampaignCode code, DateTimeOffset at) =>
        book.Find(code)?.Window.StatusAt(at) ?? CampaignStatus.Off;
}
