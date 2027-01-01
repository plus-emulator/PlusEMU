using Plus.Database;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Helpers;

public sealed record ClosedHelpCase(
    HelpRequestType Type,
    int RequesterId,
    int HelperId,
    string Description,
    DateTimeOffset AskedAt,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    HelpEnd End,
    bool? WasHelpful,
    bool IsReported,
    IReadOnlyList<HelpMessage> Messages);

[Singleton]
public interface IHelpCaseStore
{
    /// <summary>
    /// Keeps a closed case with its chat. Returns true when the helper earned the reward: the player was happy, the helper is below
    /// the limit of the day and got no reward for the same player that day.
    /// </summary>
    bool Save(ClosedHelpCase help, int rewardDailyLimit);
}

public sealed class HelpCaseStore(IDatabase database) : IHelpCaseStore
{
    public bool Save(ClosedHelpCase help, int rewardDailyLimit) => throw new NotImplementedException();
}
