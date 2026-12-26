using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms.AI;

namespace Plus.HabboHotel.Rooms;

public partial class RoomItemHandling
{
    internal bool TryFeedPet(Item food, Pet pet, int bites, int energy, int experience, Action publish)
    {
        RoomItemTransfer? transfer;

        lock (pet) {
            if (pet.Meal != null || !pet.PlacedInRoom || pet.RoomId != _room.Id || !TryReserveTransfers([food], out transfer, invalidateSaves: true)) {
                return false;
            }

            Interlocked.Increment(ref pet.Placement);
            pet.Meal = _store.FeedPet(new(food.Id, food.OwnerId, food.Definition.Id, _room.Id, bites,
                pet.PetId, pet.OwnerId, pet.Energy + energy, Math.Min(Pet.MaxExperience, pet.Experience + experience)));
        }

        _ = FinishMeal();

        return true;

        async Task FinishMeal()
        {
            // An unconfirmed meal keeps the pet and its food reserved until the room reloads.
            if (await pet.Meal.ConfigureAwait(false) is not { } committed) {
                return;
            }

            _room.RunFastPass(() =>
            {
                try {
                    if (committed && TransferIsCurrent(transfer!, food)) {
                        if (bites == PetFood.Bites) {
                            RemoveRoomItem(food);
                            CompleteTransfer(transfer!, food);
                        }

                        publish();
                    }
                }
                finally {
                    pet.Meal = null;
                    CancelUnstartedTransfer(transfer!);
                }
            });
        }
    }
}
