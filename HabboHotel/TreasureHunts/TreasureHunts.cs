using Plus.Communication.Packets.Outgoing.TreasureHunts;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.GameClients;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.TreasureHunts;

[Singleton]
public interface ITreasureHunts
{
    /// <summary>Counts a step the player found. The steps can be found in any order.</summary>
    void FindStep(GameClient session, string hunt, string step);
}

public sealed class TreasureHunts(ITreasureHuntStore store, ICampaigns campaigns, IBadgeManager badges, IGameClientManager clients, TimeProvider clock) : ITreasureHunts
{
    private readonly RequestPace _pace = new(clock, TimeSpan.FromMilliseconds(500));

    public void FindStep(GameClient session, string hunt, string step)
    {
        // The pace also slows down a player who guesses the codes.
        if (hunt.Length is 0 or > 64 || step.Length is 0 or > 64 || _pace.Refuse(session) || store.Find(hunt) is not { } found ||
            !campaigns.Book.IsLive(found.CampaignId, clock.GetUtcNow()) || !store.HasStep(found.Id, step)) {
            return;
        }

        var habbo = session.GetHabbo();
        var level = habbo.Access.Membership.Active(clock.GetUtcNow()) ? found.MinLevelPaying : found.MinLevel;

        if (habbo.AccountLevel < level) {
            session.Send(new TreasureHuntFailComposer(found.Code, found.MinLevel, found.MinLevelPaying));

            return;
        }

        var result = store.Complete(found, habbo, step);

        if (!result.IsNew) {
            return;
        }

        if (result.Badge is { } badge) {
            badges.PublishBadge(habbo, badge);
        }

        session.Send(new TreasureHuntUpdateComposer(found.Code, result.Done, found.Steps));

        if (result.IsFirstWinner) {
            clients.SendPacket(new TreasureHuntFirstWinnerComposer(found.Code, habbo.Id, habbo.Username, habbo.Look, habbo.Gender));
        }
    }
}
