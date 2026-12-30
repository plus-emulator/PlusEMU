using System.Data;
using Dapper;
using Plus.HabboHotel.Rooms.AI;

namespace Plus.HabboHotel.Rooms.Chat.Commands;

internal static class BotCommandStore
{
    internal static void RemoveBot(IDbConnection connection, int botId) =>
        connection.Execute("UPDATE bots SET room_id=0 WHERE id=@id LIMIT 1", new { Id = botId });

    internal static void RemovePet(IDbConnection connection, IDbTransaction transaction, Pet pet)
    {
        connection.Execute("UPDATE bots SET room_id=0,x=0,y=0,z=0 WHERE id=@petId LIMIT 1", new { petId = pet.PetId }, transaction);
        connection.Execute("UPDATE bots_petdata SET experience=@experience,energy=@energy,nutrition=@nutrition,respect=@respect WHERE id=@petId LIMIT 1",
            new { pet.Experience, pet.Energy, pet.Nutrition, pet.Respect, petId = pet.PetId }, transaction);
    }
}
