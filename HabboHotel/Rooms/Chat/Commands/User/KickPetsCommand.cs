using Plus.HabboHotel.Rooms.AI;
using Plus.Communication.Packets.Outgoing.Inventory.Pets;
using Plus.Database;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms.Chat.Commands.User;

internal class KickPetsCommand : IChatCommand
{
    private readonly IGameClientManager _gameClientManager;
    private readonly IDatabase _database;
    public string Key => "kickpets";

    public string Parameters => "";

    public string Description => "Kick all of the pets from the room.";

    public KickPetsCommand(IGameClientManager gameClientManager, IDatabase database)
    {
        _gameClientManager = gameClientManager;
        _database = database;
    }

    public void Execute(GameClient session, Room room, string[] parameters)
    {
        if (!room.CheckRights(session, true)) {
            session.SendWhisper("Oops, only the room owner can run this command!");

            return;
        }

        if (room.GetRoomUserManager().GetPets().Count == 0) {
            session.SendWhisper("Oops, there isn't any pets in here!?");
        }

        foreach (var bot in room.GetRoomUserManager().GetUserList().ToList()) {
            if (bot?.PetData is not { PetId: > 0 }) {
                continue;
            }

            var pet = bot.PetData;
            using var connection = _database.Connection();
            connection.Open();
            using var transaction = connection.BeginTransaction();
            BotCommandStore.RemovePet(connection, transaction, pet);
            transaction.Commit();

            room.GetGameMap().Navigation!.Mounts.DetachPickedUpHorse(bot);

            pet.RoomId = 0;
            pet.PlacedInRoom = false;
            room.GetRoomUserManager().RemoveBot(bot.VirtualId, false);
            var ownerClient = _gameClientManager.GetClientByUserId(pet.OwnerId);

            // The owner's loaded inventory mirrors the kicked pet; one that is not loaded picks it up from storage later.
            if (ownerClient?.GetHabbo()?.Inventory is { } ownerInventory && ownerInventory.Pets.AddPet(pet)) {
                ownerClient.Send(new PetInventoryComposer(PetAppearanceSnapshots.Inventory(ownerInventory.Pets.Pets.Values.ToList())));
            }
        }

        session.SendWhisper("All pets have been kicked from the room.");
    }
}
