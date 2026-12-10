namespace Plus.Plugin;

public enum CampaignStatus
{
    Off = 0,
    Upcoming = 1,
    Live = 2,
    Ended = 3,
}

/// <summary>When a campaign is live. The start is inclusive, the end is exclusive and a null bound is open.</summary>
public sealed record CampaignWindow(bool Enabled, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt)
{
    /// <summary>False when the end is not after the start.</summary>
    public bool IsValid => StartsAt is not { } start || EndsAt is not { } end || end > start;

    public CampaignStatus StatusAt(DateTimeOffset now)
    {
        if (!Enabled) {
            return CampaignStatus.Off;
        }

        if (now < StartsAt) {
            return CampaignStatus.Upcoming;
        }

        return now >= EndsAt ? CampaignStatus.Ended : CampaignStatus.Live;
    }

    /// <summary>The first start or end after <paramref name="now"/>, or null when time alone changes nothing.</summary>
    public DateTimeOffset? NextBoundaryAfter(DateTimeOffset now)
    {
        if (!Enabled) {
            return null;
        }

        if (now < StartsAt) {
            return StartsAt;
        }

        return now < EndsAt ? EndsAt : null;
    }
}
