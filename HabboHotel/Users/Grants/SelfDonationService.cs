using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;

namespace Plus.HabboHotel.Users.Grants;

public enum SelfDonationResult
{
    Success = 0,
    NotAllowed = 1,
    Failed = 2
}

public interface ISelfDonationService
{
    Task<SelfDonationResult> Donate(GameClient session, bool isWallItem, int spriteId, int amount);
}

public sealed class SelfDonationService(IUserGrantService grants, IItemDataManager itemData) : ISelfDonationService
{
    public const int MaxAmount = 500;

    public Task<SelfDonationResult> Donate(GameClient session, bool isWallItem, int spriteId, int amount) => throw new NotImplementedException();
}
