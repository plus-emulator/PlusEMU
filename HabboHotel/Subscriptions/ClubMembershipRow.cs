namespace Plus.HabboHotel.Subscriptions;

/// <summary>Database projection with property setters; the registered UTC handler materializes each instant.</summary>
internal sealed class ClubMembershipRow
{
    internal const string Columns = "expires_at AS ExpiresAt, started_at AS StartedAt, first_started_at AS FirstStartedAt, past_seconds AS PastSeconds, modified_at AS ModifiedAt, gifts_claimed AS GiftsClaimed";

    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FirstStartedAt { get; set; }
    public long PastSeconds { get; set; }
    public DateTimeOffset? ModifiedAt { get; set; }
    public int GiftsClaimed { get; set; }

    public ClubMembership ToMembership() => new(ExpiresAt, StartedAt, FirstStartedAt, PastSeconds, ModifiedAt, GiftsClaimed);
}
