using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms.AI.MonsterPlants;

[Singleton]
public interface IMonsterPlantHarvestService
{
    /// <summary>The room owner turns a dead plant into compost. The compost belongs to the owner of the plant.</summary>
    void Compost(Room room, GameClient session, int petId);

    /// <summary>A player turns his own grown plant that has not bred into a seed of the same rarity.</summary>
    void Harvest(Room room, GameClient session, int petId);
}

public sealed class MonsterPlantHarvestService(IMonsterPlantHarvestStore store, IItemDataManager definitions, ISettingsManager settings, TimeProvider clock)
    : IMonsterPlantHarvestService
{
    private const string CompostItemName = "mnstr_compost";
    private const string SeedItemName = "mnstr_seed";

    public void Compost(Room room, GameClient session, int petId)
    {
        lock (room.MonsterPlantSync) {
            if (!IsEnabled("monsterplants.compost.enabled") || Find(room, session, petId) is not { } user || !room.CheckRights(session, true)
                || !user.PetData!.Plant!.IsDead(clock.GetUtcNow()) || definitions.GetItemByName(CompostItemName) is not { } definition) {
                return;
            }

            using var placement = room.GetRoomItemHandler().BeginPlacement();

            if (!placement.Allowed || store.Compost(new(petId, user.PetData.OwnerId, room.Id, definition.Id, user.X, user.Y, user.Z)) is not { } id) {
                return;
            }

            room.GetRoomUserManager().RemoveBot(user.VirtualId, false);
            room.GetRoomItemHandler().PublishStoredFloorItem(new()
            {
                Id = id,
                BaseItem = checked((int)definition.Id),
                OwnerId = (uint)user.PetData.OwnerId,
                RoomId = room.Id,
                Definition = definition,
                ExtraData = FurniExtraData.Load(definition, "", keepLegacy: true),
                GetX = user.X,
                GetY = user.Y,
                GetZ = user.Z
            });
        }
    }

    public void Harvest(Room room, GameClient session, int petId)
    {
        lock (room.MonsterPlantSync) {
            var habbo = session.GetHabbo();

            if (!IsEnabled("monsterplants.harvest.enabled") || Find(room, session, petId) is not { } user || user.PetData!.OwnerId != habbo.Id
                || !user.PetData.Plant!.CanBreedNow(clock.GetUtcNow()) || definitions.GetItemByName(SeedItemName) is not { } definition
                || store.Harvest(user.PetData.Plant, habbo, room.Id, definition) is not { } seed) {
                return;
            }

            room.GetRoomUserManager().RemoveBot(user.VirtualId, false);
            var stored = seed.ToInventoryItem();

            if (habbo.Inventory?.Furniture.AddItem(stored) == true) {
                session.Send(new FurniListNotificationComposer(seed.Id, 1));
                session.Send(new FurniListAddComposer(InventoryItemSnapshot.Capture(stored)));
            }
        }
    }

    private bool IsEnabled(string setting) => settings.GetOptionalValue(setting) is not "0";

    private static RoomUser? Find(Room room, GameClient session, int petId) =>
        ReferenceEquals(session.GetHabbo().CurrentRoom, room) && room.GetRoomUserManager().TryGetPet(petId, out var user) && user.PetData?.Plant != null ? user : null;
}
