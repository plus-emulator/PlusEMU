using Plus.Core.Settings;

namespace Plus.HabboHotel.Users.Respect;

/// <summary>Whether and for how many duckets a player buys new respects. Once per day.</summary>
public readonly record struct RespectReplenishRules(bool IsEnabled, int Cost)
{
    private const int DefaultCost = 20;

    public int PerDay => IsEnabled ? 1 : 0;

    public static RespectReplenishRules Read(ISettingsManager settings) => new(
        settings.GetOptionalValue("respect.replenish.enabled") is not "0",
        int.TryParse(settings.GetOptionalValue("respect.replenish.cost"), out var cost) && cost >= 0 ? cost : DefaultCost);
}
