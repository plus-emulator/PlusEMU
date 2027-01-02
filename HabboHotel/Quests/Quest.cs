using Plus.HabboHotel.Campaigns;
using Plus.Plugin;

namespace Plus.HabboHotel.Quests;

/// <summary>A campaign quest opens and closes at these offsets from its campaign's start. A null offset follows the campaign's own bound.</summary>
public sealed record QuestSchedule(CampaignId Campaign, int? OpensAfterSeconds = null, int? ClosesAfterSeconds = null);

public class Quest
{
    public Quest(int id, string category, int number, QuestType goalType, int goalData, string name,
        int reward, string dataBit, int rewardType, QuestSchedule? schedule = null,
        string chainCode = Quest.MainChain, int sortOrder = 1)
    {
        Id = id;
        Category = category;
        Number = number;
        GoalType = goalType;
        GoalData = goalData;
        Name = name;
        Reward = reward;
        DataBit = dataBit;
        RewardType = rewardType;
        Schedule = schedule;
        ChainCode = chainCode;
        SortOrder = sortOrder;
    }

    public const string MainChain = "MAIN_CHAIN";
    public const string DailyCategory = "daily";

    public int Id { get; }
    public string Category { get; }
    public string DataBit { get; }
    public int GoalData { get; }
    public QuestType GoalType { get; }
    public string Name { get; }
    public int Number { get; }
    public int Reward { get; }
    public int RewardType { get; }

    /// <summary>Null for a permanent quest.</summary>
    public QuestSchedule? Schedule { get; }

    public string ChainCode { get; }
    public int SortOrder { get; }

    /// <summary>A daily quest is offered on the hotel view and can be done again on another day.</summary>
    public bool IsDaily => Category == DailyCategory;

    public string ActionName => QuestTypeUtillity.GetString(GoalType);

    /// <summary>A permanent quest is always open. A campaign quest is open while its campaign is live and inside its own offsets.</summary>
    public bool IsOpen(CampaignBook book, DateTimeOffset now)
    {
        if (Schedule is not { } schedule) {
            return true;
        }

        if (NeverOpens) {
            return false;
        }

        if (book.Find(schedule.Campaign) is not { } campaign || campaign.Window.StatusAt(now) != CampaignStatus.Live) {
            return false;
        }

        return !(Offset(campaign, schedule.OpensAfterSeconds) > now) && !(Offset(campaign, schedule.ClosesAfterSeconds) <= now);
    }

    /// <summary>When the quest closes: its own close or its campaign's end, whichever comes first. Null when it never closes.</summary>
    public DateTimeOffset? ClosesAt(CampaignBook book)
    {
        if (Schedule is not { } schedule || book.Find(schedule.Campaign) is not { } campaign) {
            return null;
        }

        var end = campaign.Window.EndsAt;

        return Offset(campaign, schedule.ClosesAfterSeconds) is { } close && !(end <= close) ? close : end;
    }

    /// <summary>Whether the quest's window is over for good: it never opens, or it closed before now. A permanent quest never ends.</summary>
    public bool IsEndedAt(CampaignBook book, DateTimeOffset now) => NeverOpens || ClosesAt(book) <= now;

    // A window that closes when or before it opens, like an untimed xmas2012 day, stays shut even when the campaign loses its start.
    private bool NeverOpens => Schedule is { ClosesAfterSeconds: { } closes } schedule && closes <= (schedule.OpensAfterSeconds ?? 0);

    /// <summary>The next moment after now when the quest's own offsets open or close it inside its enabled campaign.</summary>
    public DateTimeOffset? NextChangeAfter(CampaignBook book, DateTimeOffset now)
    {
        if (Schedule is not { } schedule || book.Find(schedule.Campaign) is not { Window.Enabled: true } campaign || NeverOpens) {
            return null;
        }

        // The campaign's own timer handles the campaign bounds.
        return new[] { Offset(campaign, schedule.OpensAfterSeconds), Offset(campaign, schedule.ClosesAfterSeconds) }
            .Where(at => at > now && at > campaign.Window.StartsAt && !(at >= campaign.Window.EndsAt)).Min();
    }

    // The offsets count from the campaign start, so a campaign without a start opens and closes its quests at its own bounds.
    private static DateTimeOffset? Offset(Campaign campaign, int? seconds) =>
        campaign.Window.StartsAt is { } start && seconds is { } offset ? start.AddSeconds(offset) : null;

    public int CompletionProgress => GoalType == QuestType.ExploreFindItem ? 1 : GoalData;

    public bool IsCompleted(int progress) => progress >= CompletionProgress;
}
