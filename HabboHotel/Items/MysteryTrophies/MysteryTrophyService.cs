using Plus.HabboHotel.Catalog;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Items.MysteryTrophies;

[Singleton]
public interface IMysteryTrophyService
{
    /// <summary>Turns the player's own mystery trophy into one of its prizes, with the text of the player on it.</summary>
    void Open(Room room, GameClient session, uint itemId, string text);
}

public sealed class MysteryTrophyService(IMysteryTrophyStore store, IItemDataManager definitions, ICatalogFurniExtraData furniData, TimeProvider clock) : IMysteryTrophyService
{
    private const int MaxTextLength = 300;

    public void Open(Room room, GameClient session, uint itemId, string text)
    {
        var items = room.GetRoomItemHandler();

        if (!ReferenceEquals(session.GetHabbo().CurrentRoom, room) || items.GetItem(itemId) is not { } box) {
            return;
        }

        lock (box) {
            if (!ReferenceEquals(items.GetItem(itemId), box) || box.IsTemporary || box.IsBuildersClub || box.Rental != null || box.OwnerId != session.GetHabbo().Id
                || box.Definition?.InteractionType != InteractionType.MysteryTrophy || PickPrize() is not { } prize) {
                return;
            }

            using var placement = items.BeginPlacement();

            if (!placement.Allowed) {
                return;
            }

            var today = clock.GetLocalNow();
            var data = $"{session.GetHabbo().Username}\t{today.Day}-{today.Month}-{today.Year}\t{furniData.ReadText(session, text, MaxTextLength, allowBreaks: true)}";

            if (store.Open(new(box.Id, box.Definition.Id, box.OwnerId, room.Id, box.GetX, box.GetY, box.GetZ, box.Rotation, prize.Id, data)) is not { } prizeId) {
                return;
            }

            items.RemoveFurniture(session, box);
            items.PublishStoredFloorItem(new()
            {
                Id = prizeId,
                BaseItem = checked((int)prize.Id),
                OwnerId = box.OwnerId,
                RoomId = room.Id,
                Definition = prize,
                ExtraData = FurniExtraData.Load(prize, data, keepLegacy: true),
                GetX = box.GetX,
                GetY = box.GetY,
                GetZ = box.GetZ,
                Rotation = box.Rotation
            });
        }
    }

    private ItemDefinition? PickPrize()
    {
        var prizes = store.Prizes().Select(prize => (Definition: definitions.GetItemByName(prize.ItemName), prize.Weight))
            .Where(prize => prize.Definition is { Type: ItemType.Floor }).ToArray();
        var roll = Random.Shared.Next(Math.Max(1, prizes.Sum(prize => prize.Weight)));

        return prizes.FirstOrDefault(prize => (roll -= prize.Weight) < 0).Definition;
    }
}
