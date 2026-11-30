using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Communication.Packets.Outgoing.Rooms.AI.Pets;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms.AI.MonsterPlants;

/// <summary>The pet products a room hears about, as the room chat line it shows.</summary>
public enum PetSupplement
{
    Revive = 2,
    RebreedFertilizer = 3,
    SpeedFertilizer = 4
}

[Singleton]
public interface IMonsterPlantProductService
{
    /// <summary>
    /// Uses a revival potion, rebreeding potion or fertiliser from the room or the inventory on the user's own plant.
    /// Returns false when the pet is not a monster plant, so another pet product handler can take it.
    /// </summary>
    bool TryUse(Room room, GameClient session, uint itemId, int petId);
}

public sealed class MonsterPlantProductService(IMonsterPlantStore store, TimeProvider clock) : IMonsterPlantProductService
{
    public bool TryUse(Room room, GameClient session, uint itemId, int petId)
    {
        if (!room.GetRoomUserManager().TryGetPet(petId, out var user) || user.PetData?.Plant == null) {
            return false;
        }

        lock (room.MonsterPlantSync) {
            Use(room, session, user, itemId);
        }

        return true;
    }

    private void Use(Room room, GameClient session, RoomUser user, uint itemId)
    {
        var habbo = session.GetHabbo();

        if (habbo == null || !ReferenceEquals(habbo.CurrentRoom, room) || user.PetData is not { Plant: not null } pet || pet.OwnerId != habbo.Id) {
            return;
        }

        var placed = room.GetRoomItemHandler().GetItem(itemId);
        var inventory = placed == null ? habbo.Inventory?.Furniture : null;
        var stored = inventory?.GetItem(itemId);
        var definition = placed?.Definition ?? stored?.Definition;

        if (definition == null || placed is { } item && (item.IsTemporary || item.OwnerId != habbo.Id)) {
            return;
        }

        if (stored != null && !stored.TryReserve()) {
            return;
        }

        try {
            Apply(room, session, user, pet, definition, itemId, placed != null, inventory);
        }
        finally {
            stored?.ReleaseReservation();
        }
    }

    private void Apply(Room room, GameClient session, RoomUser user, Pet pet, ItemDefinition definition, uint itemId, bool placed,
        FurnitureInventoryComponent? inventory)
    {
        var now = clock.GetUtcNow();
        var plant = pet.Plant!;
        var (used, supplement) = (FurniCategory)definition.SpecialType switch
        {
            FurniCategory.MonsterplantRevival => (plant.AfterRevival(now), PetSupplement.Revive),
            FurniCategory.MonsterplantRebreed when RebreedsRarity(definition, plant.Rarity) => (plant.AfterRebreeding(now), PetSupplement.RebreedFertilizer),
            FurniCategory.MonsterplantFertilize => (plant.AfterFertilizing(now), PetSupplement.SpeedFertilizer),
            _ => (null, default)
        };

        if (used == null || !store.UseProduct(used, itemId, placed ? room.Id : 0, session.GetHabbo().Id)) {
            return;
        }

        pet.Plant = used;

        if (placed) {
            room.GetRoomItemHandler().RemoveFurniture(session, itemId);
        }
        else if (inventory != null) {
            inventory.RemoveItem(itemId);
            session.Send(new FurniListRemoveComposer(itemId));
        }

        (user.BotAi as MonsterPlantBot)?.Announce();
        room.SendPacket(new PetSupplementedNotificationComposer(pet.PetId, session.GetHabbo().Id, supplement));
    }

    /// <summary>Each rebreeding potion is for one band of plant rarity.</summary>
    private static bool RebreedsRarity(ItemDefinition potion, int rarity) => potion.ItemName switch
    {
        "mnstr_rebreed" => rarity <= 5,
        "mnstr_rebreed_2" => rarity is >= 6 and <= 8,
        "mnstr_rebreed_3" => rarity >= 9,
        _ => true
    };
}
