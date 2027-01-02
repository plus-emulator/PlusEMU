using Plus.Communication.Packets.Outgoing.Badges;
using Plus.HabboHotel.Badges.Rarity;
using Plus.HabboHotel.GameClients;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Badges;

[Singleton]
public interface IBadgeInformationService
{
    /// <summary>Tells how many players own a badge and how rare it is.</summary>
    void ShowInfo(GameClient session, string badgeCode);

    /// <summary>Tells whether the player already got the badge of a request code.</summary>
    void ShowRequest(GameClient session, string requestCode);

    /// <summary>Gives the badge of an open request code, once for each player.</summary>
    void Request(GameClient session, string requestCode);
}

public sealed class BadgeInformationService(IBadgeManager badges, IBadgeRequestStore store, TimeProvider clock) : IBadgeInformationService
{
    private const int MaxCodeLength = 50;

    public void ShowInfo(GameClient session, string badgeCode)
    {
        if (badgeCode.Length is 0 or > MaxCodeLength) {
            return;
        }

        session.Send(new BadgeInfoComposer(badgeCode, BadgeLeaderboardSnapshot.Current.Rarity.Get(badgeCode)));
    }

    public void ShowRequest(GameClient session, string requestCode)
    {
        if (requestCode.Length is > 0 and <= MaxCodeLength) {
            session.Send(new BadgeRequestStatusComposer(requestCode, store.HasRequested(session.GetHabbo().Id, requestCode)));
        }
    }

    public void Request(GameClient session, string requestCode)
    {
        if (requestCode.Length is 0 or > MaxCodeLength) {
            return;
        }

        if (store.Fulfil(session.GetHabbo(), requestCode, clock.GetUtcNow()) is { } badge) {
            badges.PublishBadge(session.GetHabbo(), badge);
        }

        ShowRequest(session, requestCode);
    }
}
