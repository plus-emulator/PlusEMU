using Microsoft.Extensions.Logging;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Users.Respect;

namespace Plus.HabboHotel.Users.UserData;

internal class LoadStatisticsLoginTask : IUserDataLoadingTask
{
    private readonly IHabboStatsService _habboStatsService;
    private readonly IGroupManager _groups;
    private readonly TimeProvider _clock;
    private readonly ILogger<LoadStatisticsLoginTask> _logger;
    private readonly IQuestManager? _quests;
    private readonly IRespectReplenishService? _respects;

    public LoadStatisticsLoginTask(IHabboStatsService habboStatsService, IGroupManager groups,
        TimeProvider clock, ILogger<LoadStatisticsLoginTask> logger, IQuestManager? quests = null,
        IRespectReplenishService? respects = null)
    {
        _habboStatsService = habboStatsService;
        _groups = groups;
        _clock = clock;
        _logger = logger;
        _quests = quests;
        _respects = respects;
    }

    public async Task Load(Habbo habbo)
    {
        if (habbo == null) {
            throw new ArgumentNullException(nameof(habbo));
        }

        try {
            var stats = await _habboStatsService.LoadHabboStats(habbo.Id);

            var day = TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), _clock.LocalTimeZone).ToString("MM/dd");

            if (stats.RespectsTimestamp != day) {
                var dailyRespects = 10;
                stats.DailyRespectPoints = dailyRespects;
                stats.DailyPetRespectPoints = dailyRespects;
                stats.RespectsTimestamp = day;

                await _habboStatsService.UpdateDailyRespectsAndTimestamp(habbo.Id, dailyRespects, stats.RespectsTimestamp);
            }

            if (!_groups.TryGetGroup(stats.FavouriteGroupId, out var group) || !group.IsMember(habbo.Id)) {
                stats.FavouriteGroupId = 0;
            }

            // An active quest whose campaign ended or closed while the player was away is no longer active. Its progress stays.
            if (_quests?.GetQuest(stats.QuestId) is { } active && !_quests.IsOpen(active)) {
                stats.QuestId = 0;
            }

            stats.RespectReplenishesLeft = _respects?.ReplenishesLeft(habbo.Id) ?? 0;
            habbo.HabboStats = stats;
        }
        catch (Exception e) {
            _logger.LogError(e, "Failed to load statistics for {UserId}", habbo.Id);
        }
    }
}
