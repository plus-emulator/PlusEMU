using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Users.Inventory.Furniture;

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

/// <summary>The wired sandbox donation tool: a user with <see cref="PermissionKeys.CatalogSelfDonation"/> gives himself furni of one type.</summary>
public sealed class SelfDonationService(IUserGrantService grants, IItemDataManager itemData) : ISelfDonationService
{
    public const int MaxAmount = 500;

    public async Task<SelfDonationResult> Donate(GameClient session, bool isWallItem, int spriteId, int amount)
    {
        var habbo = session.GetHabbo();

        if (habbo?.Access?.Can(PermissionKeys.CatalogSelfDonation) != true) {
            return SelfDonationResult.NotAllowed;
        }

        var type = isWallItem ? ItemType.Wall : ItemType.Floor;
        var definition = itemData.Items.Values.Where(item => item.SpriteId == spriteId && item.Type == type).MinBy(item => item.Id);

        if (amount is < 1 or > MaxAmount || definition == null) {
            return SelfDonationResult.Failed;
        }

        for (var left = amount; left > 0; left -= GrantBundle.MaxFurnitureAmount) {
            if (!(await grants.GiveFurni(habbo.Id, definition.Id, Math.Min(left, GrantBundle.MaxFurnitureAmount))).Succeeded) {
                return SelfDonationResult.Failed;
            }
        }

        return SelfDonationResult.Success;
    }
}
