using Plus.Communication.Packets.Outgoing.Handshake;
using Plus.Communication.Packets.Outgoing.Notifications;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Quests;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Respect;

[Singleton]
public interface IRespectReplenishService
{
    /// <summary>How many times the player can still buy new respects today.</summary>
    int ReplenishesLeft(int userId);

    /// <summary>Sells a player without respects the full number of the day.</summary>
    void Replenish(GameClient session);
}

public sealed class RespectReplenishService(IRespectReplenishStore store, ISettingsManager settings, IRewardTrackManager rewards, TimeProvider clock)
    : IRespectReplenishService
{
    private DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    public int ReplenishesLeft(int userId)
    {
        var rules = RespectReplenishRules.Read(settings);

        return rules.IsEnabled && !store.HasReplenished(userId, Today) ? rules.PerDay : 0;
    }

    public void Replenish(GameClient session)
    {
        var habbo = session.GetHabbo();
        var rules = RespectReplenishRules.Read(settings);

        lock (habbo.WalletSync) {
            var respects = habbo.DailyRespectLimit;

            if (!rules.IsEnabled || habbo.HabboStats is not { DailyRespectPoints: <= 0, RespectReplenishesLeft: > 0 } stats
                || !store.Replenish(habbo, Today, rules.Cost, respects)) {
                return;
            }

            stats.DailyRespectPoints = respects;
            stats.RespectReplenishesLeft = 0;
        }

        session.Send(new UserObjectComposer(UserObjectSnapshot.Capture(habbo)));
        session.Send(new HabboActivityPointNotificationComposer(habbo.Duckets, -rules.Cost));
        rewards.Progress(session, RewardTrackActions.ReplenishRespect);
    }
}
