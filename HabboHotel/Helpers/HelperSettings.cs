using Plus.Core.Settings;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Helpers;

public sealed record HelperSettings(
    bool IsEnabled,
    TimeSpan AnswerTime,
    TimeSpan QueueTime,
    TimeSpan RequestCooldown,
    int RewardType,
    int RewardAmount,
    int RewardDailyLimit)
{
    public static HelperSettings Read(ISettingsManager settings) => new(
        settings.GetOptionalValue("helpers.enabled") != "0",
        TimeSpan.FromSeconds(Number(settings, "helpers.answer_seconds", 30, 5, 600)),
        TimeSpan.FromSeconds(Number(settings, "helpers.queue_seconds", 300, 10, 3600)),
        TimeSpan.FromSeconds(Number(settings, "helpers.request_cooldown_seconds", 60, 0, 86400)),
        Number(settings, "helpers.reward_type", ActivityPointType.Duckets, -1, int.MaxValue),
        Number(settings, "helpers.reward_amount", 0, 0, 100000),
        Number(settings, "helpers.reward_daily_limit", 10, 0, 1000));

    internal static int Number(ISettingsManager settings, string key, int standard, int lowest, int highest) =>
        int.TryParse(settings.GetOptionalValue(key), out var value) ? Math.Clamp(value, lowest, highest) : standard;
}

public sealed record ChatReviewSettings(
    bool IsEnabled,
    TimeSpan AnswerTime,
    TimeSpan VotingTime,
    int Guardians,
    int VotesNeeded,
    TimeSpan RecordTime,
    int RecordLines,
    TimeSpan ReportCooldown,
    int InvalidReports,
    TimeSpan InvalidReportsTime,
    TimeSpan MuteForBad,
    TimeSpan MuteForVeryBad)
{
    public static ChatReviewSettings Read(ISettingsManager settings)
    {
        var guardians = HelperSettings.Number(settings, "chat_reviews.guardians", 5, 1, 9);

        return new(
            settings.GetOptionalValue("helpers.enabled") != "0" && settings.GetOptionalValue("chat_reviews.enabled") != "0",
            TimeSpan.FromSeconds(HelperSettings.Number(settings, "chat_reviews.answer_seconds", 30, 5, 600)),
            TimeSpan.FromSeconds(HelperSettings.Number(settings, "chat_reviews.voting_seconds", 120, 15, 3600)),
            guardians,
            HelperSettings.Number(settings, "chat_reviews.votes_needed", 3, 1, guardians),
            TimeSpan.FromMinutes(HelperSettings.Number(settings, "chat_reviews.record_minutes", 15, 1, 1440)),
            HelperSettings.Number(settings, "chat_reviews.record_lines", 50, 1, 200),
            TimeSpan.FromSeconds(HelperSettings.Number(settings, "chat_reviews.report_cooldown_seconds", 300, 0, 86400)),
            HelperSettings.Number(settings, "chat_reviews.invalid_reports", 3, 0, 100),
            TimeSpan.FromHours(HelperSettings.Number(settings, "chat_reviews.invalid_reports_hours", 24, 1, 720)),
            TimeSpan.FromMinutes(HelperSettings.Number(settings, "chat_reviews.mute_minutes_bad", 0, 0, 10080)),
            TimeSpan.FromMinutes(HelperSettings.Number(settings, "chat_reviews.mute_minutes_very_bad", 0, 0, 10080)));
    }
}
