using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rewards;

public interface IRewardManager
{
    void Init();
    void CheckRewards(GameClient session);
}
