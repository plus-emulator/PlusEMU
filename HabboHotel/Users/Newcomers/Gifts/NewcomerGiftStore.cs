using Dapper;
using Plus.Database;
using Plus.HabboHotel.Catalog.Utilities;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Subscriptions;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Newcomers.Gifts;

[Singleton]
public interface INewcomerGiftStore
{
    /// <summary>The steps of a day whose gift this player did not take yet.</summary>
    IReadOnlyList<NewcomerGiftStep> Open(int userId, int day);

    /// <summary>Hands over a gift and closes its step, all or nothing. Null when the step was closed already.</summary>
    NewcomerGrant? Claim(NewcomerGiftOrder order);
}

public sealed class NewcomerGiftStore(IDatabase database, IItemFactory items) : INewcomerGiftStore
{
    public IReadOnlyList<NewcomerGiftStep> Open(int userId, int day)
    {
        using var connection = database.Connection();
        var gifts = connection.Query<GiftRow>("SELECT id AS Id, step AS Step, picture AS Picture, menu_text AS MenuText FROM newcomer_gifts AS gift WHERE day = @day " +
            "AND NOT EXISTS (SELECT 1 FROM user_newcomer_gifts AS taken WHERE taken.user_id = @userId AND taken.day = gift.day AND taken.step = gift.step) ORDER BY step, position",
            new { userId, day }).ToList();

        if (gifts.Count == 0) {
            return [];
        }

        var products = connection.Query<ProductRow>("SELECT gift_id AS GiftId, kind AS Kind, product_code AS ProductCode, text_key AS TextKey, reward AS Reward, amount AS Amount " +
            "FROM newcomer_gift_products WHERE gift_id IN @ids ORDER BY position", new { ids = gifts.Select(gift => gift.Id) }).ToLookup(product => product.GiftId);

        return [.. gifts.GroupBy(gift => gift.Step).Select(step => new NewcomerGiftStep(day, step.Key, [.. step.Select(gift => new NewcomerGift(gift.Id, gift.Picture, gift.MenuText,
            [.. products[gift.Id].Select(product => product.Capture())]))]))];
    }

    public NewcomerGrant? Claim(NewcomerGiftOrder order)
    {
        using var connection = database.Connection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        // The primary key lets only one claim of a step through, and the gift commits with it.
        if (connection.Execute("INSERT IGNORE INTO user_newcomer_gifts (user_id, day, step, gift_id, received_at) VALUES (@UserId, @Day, @Step, @GiftId, @Now)",
                new { order.UserId, order.Day, order.Step, order.GiftId, Now = order.Now.UtcDateTime }, transaction) != 1) {
            return null;
        }

        var furni = order.Furni.SelectMany(piece => items.CreateMultipleItems(connection, transaction, piece.Definition, order.UserId, "", piece.Amount)).ToList();
        var pets = order.Pets.Select(pet => PetUtility.CreatePet(connection, transaction, order.Now, order.Username, order.UserId, pet.Name, pet.Type, pet.Race, pet.Colour)
            ?? throw new InvalidOperationException("The pet of a newcomer gift was not stored.")).ToList();

        foreach (var badge in order.Badges) {
            connection.Execute("INSERT IGNORE INTO user_badges (user_id, badge_id, badge_slot) VALUES (@UserId, @badge, 0)", new { order.UserId, badge }, transaction);
        }

        if (order.ClubDays > 0 && ClubMembershipService.Extend(connection, transaction, order.UserId, order.Now, order.ClubDays) == null) {
            throw new InvalidOperationException("The club days of a newcomer gift do not fit the membership.");
        }

        transaction.Commit();

        return new(furni, pets, order.Badges, order.ClubDays);
    }

    private sealed class GiftRow
    {
        public int Id { get; set; }
        public int Step { get; set; }
        public string Picture { get; set; } = string.Empty;
        public string MenuText { get; set; } = string.Empty;
    }

    private sealed class ProductRow
    {
        public int GiftId { get; set; }
        public NewcomerRewardKind Kind { get; set; }
        public string ProductCode { get; set; } = string.Empty;
        public string TextKey { get; set; } = string.Empty;
        public string Reward { get; set; } = string.Empty;
        public int Amount { get; set; }

        public NewcomerGiftProduct Capture() => new(Kind, ProductCode, TextKey, Reward, Amount);
    }
}
