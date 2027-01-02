using System.Collections.Immutable;
using Dapper;
using Plus.Communication.Packets.Outgoing.Quests;
using Plus.Database;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.GameClients;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Quests;

[Singleton]
public interface ICampaignOfferStore
{
    IReadOnlyList<CampaignDailyOffer> Load();
}

public sealed record CampaignDailyOffer(CampaignId CampaignId, int Day, int OfferId);

public sealed class CampaignOfferStore(IDatabase database) : ICampaignOfferStore
{
    public IReadOnlyList<CampaignDailyOffer> Load()
    {
        using var connection = database.Connection();

        return [.. connection.Query<(int CampaignId, int Day, int OfferId)>("SELECT campaign_id, day, offer_id FROM campaign_daily_offers ORDER BY campaign_id, day")
            .Select(row => new CampaignDailyOffer(new CampaignId(row.CampaignId), row.Day, row.OfferId))];
    }
}

[Singleton]
public interface ISeasonalQuests
{
    /// <summary>Sends the quests of the running campaigns that are open or done. A done quest keeps its day and loses its id.</summary>
    void ShowQuests(GameClient session);

    /// <summary>Sends the shop offer of today's campaign day. Without one nothing is sent.</summary>
    void ShowDailyOffer(GameClient session);

    /// <summary>Starts the next quest of this category for a player who never had a quest.</summary>
    void StartCampaign(GameClient session, string category);
}

public sealed class SeasonalQuests(IQuestManager quests, IQuestProgressService progress, ICampaigns campaigns, ICampaignOfferStore offers, ICatalogManager catalog,
    ICatalogSnapshotService snapshots, TimeProvider clock) : ISeasonalQuests
{
    private readonly RequestPace _pace = new(clock, TimeSpan.FromMilliseconds(500));

    public void ShowQuests(GameClient session)
    {
        var book = campaigns.Book;
        var now = clock.GetUtcNow();
        var habbo = session.GetHabbo();
        session.Send(new SeasonalQuestsComposer([.. quests.GetQuests()
            .Where(quest => quest.Schedule is { } schedule && book.IsLive(schedule.Campaign, now))
            .Select(quest => (Quest: quest, IsDone: habbo.HabboStats?.QuestId != quest.Id && habbo.Quests.ContainsKey(quest.Id) && quest.IsCompleted(habbo.GetQuestProgress(quest.Id))))
            .Where(entry => entry.IsDone || quests.IsOpen(entry.Quest))
            .OrderBy(entry => entry.Quest.SortOrder).ThenBy(entry => entry.Quest.Number)
            .Select(entry => entry.IsDone ? quests.Wire(session, entry.Quest) with { Id = 0 } : quests.Wire(session, entry.Quest))]));
    }

    public void ShowDailyOffer(GameClient session)
    {
        if (_pace.Refuse(session)) {
            return;
        }

        var now = clock.GetUtcNow();

        foreach (var entry in offers.Load()) {
            if (campaigns.Book.Find(entry.CampaignId) is { } campaign && campaigns.Book.IsLive(campaign.Id, now) && entry.Day == DayOf(campaign, now) &&
                catalog.TryGetOffer(entry.OfferId, session.GetHabbo(), out var page, out var offer) && offer.Enabled) {
                session.Send(new SeasonalCalendarDailyOfferComposer(page.Id, snapshots.CaptureOffer(offer)));

                return;
            }
        }
    }

    public void StartCampaign(GameClient session, string category)
    {
        var habbo = session.GetHabbo();

        if (habbo.HabboStats is not { QuestId: 0 } || !habbo.Quests.IsEmpty) {
            return;
        }

        var next = quests.GetQuests().Where(quest => quest.Category == category && !quest.IsDaily && quests.IsOpen(quest) &&
            !(habbo.Quests.ContainsKey(quest.Id) && quest.IsCompleted(habbo.GetQuestProgress(quest.Id)))).MinBy(quest => quest.Number);

        if (next != null) {
            progress.Start(session, next.Id);
        }
    }

    private static int DayOf(Campaign campaign, DateTimeOffset now) => campaign.Window.StartsAt is { } start ? (int)(now - start).TotalDays + 1 : 1;
}
