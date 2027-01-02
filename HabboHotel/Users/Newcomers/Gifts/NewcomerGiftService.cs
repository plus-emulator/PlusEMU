using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Communication.Packets.Outgoing.Inventory.Pets;
using Plus.Communication.Packets.Outgoing.Newcomers;
using Plus.HabboHotel.Badges;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Users.Authentication;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Newcomers.Gifts;

[Singleton]
public interface INewcomerGiftService
{
    /// <summary>The open gift steps of a day, without the gifts this hotel cannot hand over.</summary>
    IReadOnlyList<NewcomerGiftStep> Open(Habbo habbo, int day);

    /// <summary>Lets the player take a gift of these steps, in the gift window or in the menu of the guide. Only what was offered can be taken.</summary>
    void Offer(GameClient session, IReadOnlyList<NewcomerGiftStep> steps, bool inWindow = true);

    /// <summary>Hands over the picked gifts. A step that was not offered or was taken before is ignored.</summary>
    Task Take(GameClient session, IReadOnlyList<NewcomerGiftChoice> choices);
}

public sealed class NewcomerGiftService(INewcomerGiftStore store, IItemDataManager items, IBadgeManager badges, IAccessControl permissions,
    IAccountSessionGate accounts, TimeProvider clock, ILogger<NewcomerGiftService> logger) : INewcomerGiftService
{
    private const int MostPieces = 50;
    private const int MostClubDays = 36500;

    public IReadOnlyList<NewcomerGiftStep> Open(Habbo habbo, int day) =>
        [.. store.Open(habbo.Id, day).Select(step => step with { Gifts = [.. step.Gifts.Where(gift => Order(habbo, step, gift) != null)] }).Where(step => step.Gifts.Count > 0)];

    public void Offer(GameClient session, IReadOnlyList<NewcomerGiftStep> steps, bool inWindow = true)
    {
        if (session.GetHabbo().Journey is not { } journey || steps.Count == 0) {
            return;
        }

        journey.Offered = steps;

        if (inWindow) {
            session.Send(new NewUserExperienceGiftOfferComposer(steps));
        }
    }

    public async Task Take(GameClient session, IReadOnlyList<NewcomerGiftChoice> choices)
    {
        if (session.GetHabbo() is not { Journey: { } journey } habbo) {
            return;
        }

        using var account = await accounts.EnterAsync(habbo.Id);

        foreach (var choice in choices) {
            if (habbo.AccessClosed || journey.Offered.FirstOrDefault(step => step.Day == choice.Day && step.Step == choice.Step) is not { } step
                || choice.Gift < 0 || choice.Gift >= step.Gifts.Count || Order(habbo, step, step.Gifts[choice.Gift]) is not { } order) {
                continue;
            }

            try {
                var grant = store.Claim(order);
                journey.Offered = [.. journey.Offered.Where(other => other != step)];

                if (grant != null) {
                    Show(session, habbo, grant);
                }
            }
            catch (Exception exception) {
                logger.LogError(exception, "Gift {GiftId} could not be given to user {UserId}", order.GiftId, habbo.Id);
            }
        }
    }

    /// <summary>What the store has to hand over for a gift, or null when this hotel cannot hand it over to this player.</summary>
    private NewcomerGiftOrder? Order(Habbo habbo, NewcomerGiftStep step, NewcomerGift gift)
    {
        var furni = new List<(ItemDefinition, int)>();
        var pets = new List<NewcomerPet>();
        var codes = new List<string>();
        var clubDays = 0;

        foreach (var product in gift.Products) {
            switch (product.Kind) {
                case NewcomerRewardKind.Furni when product.Amount is > 0 and <= MostPieces && items.GetItemByName(product.Reward) is { ProductType: "s" or "i" } definition
                                                   && !ItemGrants.NeedsLinkedData(definition):
                    furni.Add((definition, product.Amount));
                    break;
                case NewcomerRewardKind.Pet when product.Reward.Split(' ', 4) is [var type, var race, var colour, { Length: > 0 } name] && int.TryParse(type, out var petType):
                    pets.Add(new(petType, race, colour, name));
                    break;
                case NewcomerRewardKind.Badge when badges.Badges.TryGetValue(product.Reward.ToUpperInvariant(), out var badge)
                                                   && (badge.RequiredRight.Length == 0 || habbo.Access.Can(badge.RequiredRight)):
                    codes.Add(badge.Code);
                    break;
                case NewcomerRewardKind.Club when product.Amount is > 0 and <= MostClubDays:
                    clubDays += product.Amount;
                    break;
                default:
                    logger.LogWarning("Newcomer gift {GiftId} is left out: {Kind} {Reward} cannot be given", gift.Id, product.Kind, product.Reward);

                    return null;
            }
        }

        return gift.Products.Count == 0 ? null : new(habbo.Id, habbo.Username, step.Day, step.Step, gift.Id, furni, pets, codes, clubDays, clock.GetUtcNow());
    }

    private void Show(GameClient session, Habbo habbo, NewcomerGrant grant)
    {
        if (grant.ClubDays > 0) {
            permissions.Refresh(habbo.Id);
        }

        foreach (var badge in grant.Badges) {
            badges.PublishBadge(habbo, badge);
        }

        // Without a loaded inventory the gifts come from storage later.
        if (habbo.Inventory is not { } inventory) {
            return;
        }

        if (grant.Furni.Count > 0) {
            lock (habbo.InventoryMutationSync) {
                foreach (var item in grant.Furni) {
                    inventory.Furniture.AddItem(item.ToInventoryItem());
                    session.Send(new FurniListNotificationComposer(item.Id, item.IsFloorItem ? 1 : 2));
                }
            }

            session.Send(new FurniListUpdateComposer());
        }

        if (grant.Pets.Count > 0) {
            foreach (var pet in grant.Pets) {
                inventory.Pets.AddPet(pet);
                session.Send(new FurniListNotificationComposer((uint)pet.PetId, 3));
            }

            session.Send(new PetInventoryComposer(PetAppearanceSnapshots.Inventory(inventory.Pets.Pets.Values.ToList())));
        }
    }
}
