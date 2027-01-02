using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Outgoing.LandingView;
using Plus.Core;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.Campaigns;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.RoomCompetitions;
using Plus.HabboHotel.Users;
using Plus.Plugin;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.CommunityGoals;

[Singleton]
public interface ICommunityGoals
{
    Task Reload();

    /// <summary>Gives the prizes of every goal whose campaign has ended.</summary>
    void CloseEnded();

    void ShowProgress(GameClient session);

    void ShowHallOfFame(GameClient session, string code);

    void Vote(GameClient session, int option);

    /// <summary>Counts a player action for the goals that run now.</summary>
    void Count(Habbo habbo, QuestType action, int data);

    void CountCompletedQuest(Habbo habbo);
}

public sealed class CommunityGoals(ICommunityGoalStore store, IRoomCompetitionStore competitions, ICampaigns campaigns, IBadgeManager badges, IGroupManager groups,
    IGameClientManager clients, TimeProvider clock, ILogger<CommunityGoals> logger) : ICommunityGoals, IStartable
{
    private const int HallOfFameSize = 10;
    private static readonly TimeSpan TotalsAge = TimeSpan.FromSeconds(1);

    private readonly RequestPace _progressPace = new(clock, TimeSpan.FromMilliseconds(500));
    private readonly RequestPace _hallPace = new(clock, TimeSpan.FromMilliseconds(500));
    private readonly ConcurrentDictionary<int, (DateTimeOffset At, long One, long Two)> _totals = new();
    private ImmutableArray<CommunityGoal> _goals = [];

    public int StartOrder => 25;

    public async Task Start()
    {
        await Reload();
        CloseEnded();
    }

    public Task Reload()
    {
        var goals = store.Load().ToLookup(goal => goal.IsValid);

        foreach (var goal in goals[false]) {
            logger.LogWarning("Community goal {Code} is skipped: its points must be positive and its three levels must rise.", goal.Code);
        }

        _goals = [.. goals[true]];
        _totals.Clear();

        return Task.CompletedTask;
    }

    public void CloseEnded()
    {
        foreach (var goal in _goals.Where(goal => StatusOf(goal) == CampaignStatus.Ended && goal.Prizes.Count > 0)) {
            foreach (var winner in store.GivePrizes(goal)) {
                if (clients.GetClientByUserId(winner.UserId)?.GetHabbo() is { Inventory: { } inventory } habbo && !inventory.Badges.HasBadge(winner.Badge)) {
                    badges.PublishBadge(habbo, winner.Badge);
                }
            }
        }
    }

    public void ShowProgress(GameClient session)
    {
        if (!_progressPace.Refuse(session)) {
            SendProgress(session);
        }
    }

    public void ShowHallOfFame(GameClient session, string code)
    {
        if (_hallPace.Refuse(session)) {
            return;
        }

        if (_goals.FirstOrDefault(goal => goal.Code == code && IsShown(StatusOf(goal))) is { } goal) {
            session.Send(new CommunityGoalHallOfFameComposer(code, store.Top(goal.Id, HallOfFameSize)));
        }
        else if (competitions.Load().FirstOrDefault(competition => competition.Code == code && IsShown(StatusOf(competition.CampaignId))) is { } competition) {
            session.Send(new CommunityGoalHallOfFameComposer(code, competitions.Top(competition.Id, HallOfFameSize)));
        }
    }

    public void Vote(GameClient session, int option)
    {
        if (option is not (1 or 2) || Current() is not { Mode: CommunityGoalMode.Vote } goal || StatusOf(goal) != CampaignStatus.Live) {
            return;
        }

        if (store.AddVote(goal.Id, session.GetHabbo().Id, option, clock.GetUtcNow())) {
            _totals.TryRemove(goal.Id, out _);
        }

        session.Send(new CommunityVoteReceivedComposer(true));
        SendProgress(session);
    }

    public void Count(Habbo habbo, QuestType action, int data)
    {
        foreach (var goal in _goals) {
            if (goal.GoalType == action && (goal.GoalData == 0 || goal.GoalData == data)) {
                AddScore(goal, habbo.Id);
            }
        }
    }

    public void CountCompletedQuest(Habbo habbo)
    {
        foreach (var goal in _goals) {
            if (goal.GoalType == null) {
                AddScore(goal, habbo.Id);
            }
        }
    }

    private void AddScore(CommunityGoal goal, int userId)
    {
        if (goal.Mode == CommunityGoalMode.Vote || StatusOf(goal) != CampaignStatus.Live) {
            return;
        }

        var side = goal.Mode == CommunityGoalMode.Teams ? TeamOf(goal, userId) : 0;

        if (goal.Mode == CommunityGoalMode.Points || side != 0) {
            store.AddScore(goal.Id, userId, side, goal.Points, clock.GetUtcNow());
        }
    }

    private void SendProgress(GameClient session)
    {
        if (Current() is not { } goal) {
            return;
        }

        var now = clock.GetUtcNow();
        var own = store.FindScore(goal.Id, session.GetHabbo().Id);
        var (_, one, two) = _totals.AddOrUpdate(goal.Id, _ => ReadTotals(goal.Id, now), (_, known) => now - known.At < TotalsAge ? known : ReadTotals(goal.Id, now));
        var endsAt = campaigns.Book.Find(goal.CampaignId)?.Window.EndsAt;
        var secondsLeft = endsAt is { } end && end > now ? (int)Math.Min((end - now).TotalSeconds, int.MaxValue) : 0;
        session.Send(new CommunityGoalProgressComposer(new(goal.Code, StatusOf(goal) == CampaignStatus.Ended, own.Score, own.Rank, goal.Measure(one, two), secondsLeft,
            [.. goal.Prizes.Select(prize => prize.Winners)])));
    }

    private (DateTimeOffset At, long One, long Two) ReadTotals(int goalId, DateTimeOffset now)
    {
        var (one, two) = store.Totals(goalId);

        return (now, one, two);
    }

    /// <summary>The goal that runs now, or else the one that ended last and is still switched on.</summary>
    private CommunityGoal? Current() => _goals.FirstOrDefault(goal => StatusOf(goal) == CampaignStatus.Live) ??
        _goals.Where(goal => StatusOf(goal) == CampaignStatus.Ended).MaxBy(goal => campaigns.Book.Find(goal.CampaignId)?.Window.EndsAt);

    private CampaignStatus StatusOf(CommunityGoal goal) => StatusOf(goal.CampaignId);

    private CampaignStatus StatusOf(CampaignId campaign) => campaigns.Book.Find(campaign)?.Window.StatusAt(clock.GetUtcNow()) ?? CampaignStatus.Off;

    private static bool IsShown(CampaignStatus status) => status is CampaignStatus.Live or CampaignStatus.Ended;

    private int TeamOf(CommunityGoal goal, int userId) => IsIn(goal.GroupOne, userId) ? 1 : IsIn(goal.GroupTwo, userId) ? 2 : 0;

    private bool IsIn(int groupId, int userId) => groups.TryGetGroup(groupId, out var group) && group.IsMember(userId);
}
