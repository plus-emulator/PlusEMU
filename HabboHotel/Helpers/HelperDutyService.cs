using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Outgoing.Help;
using Plus.Core;
using Plus.Core.Settings;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Talents;
using Plus.HabboHotel.Users;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Helpers;

[Singleton]
public interface IHelperDutyService
{
    /// <summary>Puts a helper on or off duty and answers with the state, which opens the helper tool.</summary>
    void Update(GameClient session, bool isOnDuty, HelperDuties duties);
}

public sealed class HelperDutyService(IHelperRoster roster, IHelpService help, IChatReviewService reviews, ISettingsManager settings,
    ITalentTrackManager talents, IAchievementManager achievements, TimeProvider clock,
    ILogger<HelperDutyService> logger) : IHelperDutyService, IStartable, IDisposable
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1);

    private const int MinutesPerCount = 5;
    private ITimer? _timer;

    public int StartOrder => 80;

    public Task Start()
    {
        _timer = clock.CreateTimer(_ => Tick(), null, TickInterval, TickInterval);

        return Task.CompletedTask;
    }

    public void Dispose() => _timer?.Dispose();

    public void Update(GameClient session, bool isOnDuty, HelperDuties duties)
    {
        var habbo = session.GetHabbo();
        duties = isOnDuty ? Allowed(habbo, duties) : HelperDuties.None;
        var now = clock.GetUtcNow();
        var minutes = 0;

        lock (roster.Gate) {
            if (duties != HelperDuties.None) {
                roster.Enter(session, duties, now);
            }
            // Both services must take their offer back. A helper in a session or review stays on duty until it is over.
            else if (help.Withdraw(session) & reviews.Withdraw(session) && roster.Find(habbo.Id) is { } member) {
                minutes = CountMinutes(member, now);
                roster.Leave(habbo.Id);
            }

            session.Send(new GuideOnDutyStatusComposer(roster.Find(habbo.Id) != null, roster.Counts));
        }

        Count(session, minutes);
        help.OfferWaiting();
    }

    private HelperDuties Allowed(Habbo habbo, HelperDuties duties)
    {
        var perks = HelperPerks.Of(habbo, settings, talents.GetLevels(), achievements.Achievements);

        return !perks.CanHelp ? HelperDuties.None : perks.CanReviewChats ? duties : duties & ~HelperDuties.ChatReviews;
    }

    private void Tick()
    {
        try {
            var counts = new List<(GameClient Session, int Minutes)>();

            lock (roster.Gate) {
                var now = clock.GetUtcNow();

                foreach (var member in roster.Members.ToArray()) {
                    if (member.Habbo.AccessClosed) {
                        roster.Leave(member.Habbo.Id);
                    }
                    else if (now - member.CountedUntil >= TimeSpan.FromMinutes(MinutesPerCount)) {
                        counts.Add((member.Session, CountMinutes(member, now)));
                    }
                }
            }

            foreach (var (session, minutes) in counts) {
                Count(session, minutes);
            }
        }
        catch (Exception exception) {
            logger.LogError(exception, "Could not count the time of the helpers on duty");
        }
    }

    private static int CountMinutes(HelperOnDuty member, DateTimeOffset now)
    {
        var minutes = (int)(now - member.CountedUntil).TotalMinutes;
        member.CountedUntil += TimeSpan.FromMinutes(minutes);

        return minutes;
    }

    private void Count(GameClient session, int minutes)
    {
        if (minutes > 0) {
            achievements.ProgressAchievement(session, "ACH_GuideOnDutyPresence", minutes);
        }
    }
}
