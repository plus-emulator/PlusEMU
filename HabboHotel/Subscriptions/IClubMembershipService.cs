using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Subscriptions;

public interface IClubMembershipService
{
    DateTimeOffset? GetExpiry(int userId);

    /// <summary>
    /// Charges the offer, plus the gift wrapping when it is a gift, and extends the membership;
    /// returns the new expiry in UTC, or null when refused.
    /// </summary>
    DateTimeOffset? Purchase(Habbo habbo, ClubOffer offer, int? recipientId = null, int wrappingCredits = 0);

}
