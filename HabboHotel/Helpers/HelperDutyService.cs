using Microsoft.Extensions.Logging;
using Plus.Core;
using Plus.Core.Settings;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Talents;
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
    public int StartOrder => 80;

    public Task Start() => throw new NotImplementedException();
    public void Dispose() { }
    public void Update(GameClient session, bool isOnDuty, HelperDuties duties) => throw new NotImplementedException();
}
