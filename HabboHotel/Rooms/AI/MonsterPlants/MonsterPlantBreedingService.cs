using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Inventory.Furni;
using Plus.Communication.Packets.Outgoing.Pets;
using Plus.Communication.Packets.Outgoing.Rooms.Chat;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Rooms.AI.MonsterPlants;

[Singleton]
public interface IMonsterPlantBreedingService
{
    /// <summary>Handles a breed request (state 0), cancel (1) or accept (2) for the user's plant and another plant.</summary>
    void Breed(Room room, GameClient session, int state, int ownPetId, int otherPetId);
}

/// <summary>
/// Two grown plants of the same owner breed at once into one seed. A plant of another owner who allows breeding needs that
/// owner's answer first, and then both owners get a seed. The plants live on but cannot breed again.
/// </summary>
public sealed class MonsterPlantBreedingService(IMonsterPlantStore store, IMonsterPlantGenetics genetics, IItemDataManager items,
    IAchievementManager achievements, IRewardTrackManager rewards, TimeProvider clock) : IMonsterPlantBreedingService
{
    private const int RequestState = 0;
    private const int CancelState = 1;
    private const int AcceptState = 2;
    private const string SeedItemName = "mnstr_seed";
    private const string BredLine = "Now I know how Pete Rose felt.";

    public void Breed(Room room, GameClient session, int state, int ownPetId, int otherPetId)
    {
        if (ownPetId == otherPetId) {
            return;
        }

        lock (room.MonsterPlantSync) {
            if (Find(room, ownPetId) is not { } own || Find(room, otherPetId) is not { } other
                || OwnerOf(room, own) is not { } owner || !ReferenceEquals(owner.Client, session)) {
                return;
            }

            switch (state) {
                case RequestState:
                    Request(room, owner, own, other);
                    break;
                case CancelState:
                    Cancel(own, other);
                    break;
                case AcceptState:
                    Accept(room, owner, own, other);
                    break;
            }
        }
    }

    private void Request(Room room, PlantOwner owner, PlacedPlant own, PlacedPlant other)
    {
        if (own.Pet.OwnerId == other.Pet.OwnerId) {
            BreedPair(room, own, other, [owner]);

            return;
        }

        var now = clock.GetUtcNow();

        if (!own.Plant.CanBreedNow(now) || !other.Plant.CanBreedNow(now) || !other.Plant.BreedingPermission
            || OwnerOf(room, other) is not { } otherOwner) {
            return;
        }

        var request = new PlantBreedingRequest(own.Pet.PetId, other.Pet.PetId, owner.User, otherOwner.User, other.User);

        if (own.Bot.BreedingRequest is { } earlier) {
            if (earlier == request) {
                return;
            }

            if (own.Bot.TryEndRequest(earlier)) {
                earlier.TellAskedItIsCancelled();
            }
        }

        own.Bot.Ask(request);
        Send(otherOwner, PlantBreedingState.Requested, other, own);
    }

    private static void Cancel(PlacedPlant own, PlacedPlant other)
    {
        if (own.Bot.BreedingRequest is { } asked && asked.AskedPetId == other.Pet.PetId && own.Bot.TryEndRequest(asked)) {
            asked.TellAskedItIsCancelled();
        }

        if (other.Bot.BreedingRequest is { } received && received.AskedPetId == own.Pet.PetId && other.Bot.TryEndRequest(received)) {
            received.TellAskerItIsCancelled();
        }
    }

    private void Accept(Room room, PlantOwner owner, PlacedPlant own, PlacedPlant other)
    {
        if (other.Bot.BreedingRequest is not { } request || request.AskedPetId != own.Pet.PetId || !other.Bot.TryEndRequest(request)) {
            return;
        }

        // Both owners can have asked each other. One answer settles both requests.
        if (own.Bot.BreedingRequest is { } mirrored && mirrored.AskedPetId == other.Pet.PetId) {
            own.Bot.TryEndRequest(mirrored);
        }

        if (OwnerOf(room, other) is { } asker && ReferenceEquals(asker.User, request.Asker) && BreedPair(room, other, own, [asker, owner])) {
            return;
        }

        request.TellAskerItIsCancelled();
        request.TellAskedItIsCancelled();
    }

    private bool BreedPair(Room room, PlacedPlant first, PlacedPlant second, IReadOnlyList<PlantOwner> owners)
    {
        var now = clock.GetUtcNow();

        if (first.Plant.AfterBreeding(now) is not { } firstBred || second.Plant.AfterBreeding(now) is not { } secondBred
            || items.GetItemByName(SeedItemName) is not { } definition) {
            return false;
        }

        var gifts = owners.Select(owner => new BredSeed(owner.Habbo, genetics.BreedRarity(first.Plant.Rarity, second.Plant.Rarity))).ToArray();

        if (store.Breed(firstBred, secondBred, definition, gifts) is not { } seeds) {
            return false;
        }

        first.Pet.Plant = firstBred;
        second.Pet.Plant = secondBred;
        var results = gifts.Select((gift, index) => new PetBreedingResultSeed((int)seeds[index].Id, definition.SpriteId, definition.ItemName,
            gift.Owner.Id, gift.Owner.Username, gift.Rarity, false)).ToArray();
        var seedUpdates = owners.Select((owner, index) => AddSeed(owner, seeds[index])).ToArray();

        first.Bot.Announce();
        second.Bot.Announce();

        if (owners.Count == 2) {
            Send(owners[0], PlantBreedingState.Accepted, first, second);
            Send(owners[1], PlantBreedingState.Accepted, second, first);
        }

        foreach (var owner in owners) {
            owner.Client.Send(new PetBreedingResultComposer(results[0], results.ElementAtOrDefault(1) ?? PetBreedingResultSeed.None));
        }

        first.Bot.Gesture("rev");

        if (!room.Behavior.MuteAllPets) {
            room.SendChat(receiver => new ChatComposer(first.User.VirtualId, BredLine, 0, 0, receiver));
        }

        for (var index = 0; index < owners.Count; index++) {
            var client = owners[index].Client;
            achievements.ProgressAchievement(client, "ACH_MonsterPlantBreeder", 1);
            rewards.Progress(client, RewardTrackActions.BreedMonsterPlant);

            if (seedUpdates[index] is { } update) {
                client.Send(update);
            }
        }

        return true;
    }

    private static FurniListAddComposer? AddSeed(PlantOwner owner, Item seed)
    {
        var inventorySeed = seed.ToInventoryItem();

        if (owner.Habbo.Inventory?.Furniture.AddItem(inventorySeed) != true) {
            return null;
        }

        var update = new FurniListAddComposer(InventoryItemSnapshot.Capture(inventorySeed));
        owner.Client.Send(new FurniListNotificationComposer(seed.Id, 1));
        owner.Client.Send(update);

        return update;
    }

    private static PlacedPlant? Find(Room room, int petId) =>
        room.GetRoomUserManager().TryGetPet(petId, out var user) && user is { PetData: { Plant: { } plant } pet, BotAi: MonsterPlantBot bot }
            ? new(user, pet, plant, bot)
            : null;

    private static PlantOwner? OwnerOf(Room room, PlacedPlant plant) =>
        room.GetRoomUserManager().GetRoomUserByHabbo(plant.Pet.OwnerId) is { } user && user.GetClient() is { } client
            && client.GetHabbo() is { } habbo && ReferenceEquals(habbo.CurrentRoom, room) ? new(user, client, habbo) : null;

    private static void Send(PlantOwner owner, PlantBreedingState state, PlacedPlant own, PlacedPlant other) =>
        owner.Client.Send(new PlantBreedingStateComposer(state, own.Pet.PetId, other.Pet.PetId));

    // An owner can leave while the plants are saved, so the connection is read once.
    private sealed record PlantOwner(RoomUser User, GameClient Client, Habbo Habbo);

    private sealed record PlacedPlant(RoomUser User, Pet Pet, MonsterPlant Plant, MonsterPlantBot Bot);
}
