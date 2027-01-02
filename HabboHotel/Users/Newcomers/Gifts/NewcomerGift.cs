using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms.AI;

namespace Plus.HabboHotel.Users.Newcomers.Gifts;

public enum NewcomerRewardKind
{
    Furni,
    Pet,
    Club,
    Badge,
}

/// <summary>
/// One part of a gift. The client names it by the text key, or by the product code when the key is empty.
/// The reward is the item name of a furni, "type race colour name" of a pet or the code of a badge. The amount is the days of a club gift.
/// </summary>
public sealed record NewcomerGiftProduct(NewcomerRewardKind Kind, string ProductCode, string TextKey, string Reward, int Amount);

/// <summary>A gift a player can pick. The menu text is the row in the menu of the guide, or empty when the gift is picked in the gift window.</summary>
public sealed record NewcomerGift(int Id, string Picture, string MenuText, IReadOnlyList<NewcomerGiftProduct> Products);

/// <summary>The gifts of one step of a day. The player picks one of them.</summary>
public sealed record NewcomerGiftStep(int Day, int Step, IReadOnlyList<NewcomerGift> Gifts);

/// <summary>What a player picked in a step, counted from 0.</summary>
public readonly record struct NewcomerGiftChoice(int Day, int Step, int Gift);

public sealed record NewcomerPet(int Type, string Race, string Colour, string Name);

/// <summary>A picked gift with everything the store needs to hand it over.</summary>
public sealed record NewcomerGiftOrder(int UserId, string Username, int Day, int Step, int GiftId, IReadOnlyList<(ItemDefinition Definition, int Amount)> Furni,
    IReadOnlyList<NewcomerPet> Pets, IReadOnlyList<string> Badges, int ClubDays, DateTimeOffset Now);

public sealed record NewcomerGrant(IReadOnlyList<Item> Furni, IReadOnlyList<Pet> Pets, IReadOnlyList<string> Badges, int ClubDays);
