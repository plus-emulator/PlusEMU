using Plus.Core.Settings;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.Talents;
using Plus.HabboHotel.Users;

namespace Plus.HabboHotel.Helpers;

/// <summary>What a player may do with the helpers of the hotel.</summary>
public readonly record struct HelperPerks(bool CanAsk, bool CanHelp, bool CanReviewChats)
{
    private const string HelperToolAction = "USE_GUIDE_TOOL";
    private const string ChatReviewAction = "JUDGE_CHAT_REVIEWS";

    /// <summary>A player becomes a helper or guardian on the helper talent track, or with a permission.</summary>
    public static HelperPerks Of(Habbo habbo, ISettingsManager settings, IEnumerable<TalentTrackLevel> levels, IReadOnlyDictionary<string, Achievement> achievements) =>
        throw new NotImplementedException();
}
