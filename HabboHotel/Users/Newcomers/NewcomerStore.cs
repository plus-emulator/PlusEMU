using Plus.Database;
using Plus.HabboHotel.Items;
using Plus.Utilities.DependencyInjection;

namespace Plus.HabboHotel.Users.Newcomers;

[Singleton]
public interface INewcomerStore
{
    /// <summary>The room behind a type the client sent, or null when the hotel does not offer it.</summary>
    NewcomerRoom? FindRoom(string type);

    void Finish(int userId, NewcomerSteps step);

    /// <summary>Puts the furni in a new room, makes it the home room and finishes the room step, all or nothing.</summary>
    void MoveIn(int userId, uint roomId, NewcomerRoom room, IReadOnlyList<(ItemDefinition Definition, NewcomerRoomItem Place)> items);

    /// <summary>Removes a room that could not be furnished.</summary>
    void Discard(uint roomId);
}

public sealed class NewcomerStore(IDatabase database, IItemFactory items) : INewcomerStore
{
    private readonly IDatabase _database = database;
    private readonly IItemFactory _items = items;

    public NewcomerRoom? FindRoom(string type) => throw new NotImplementedException();
    public void Finish(int userId, NewcomerSteps step) => throw new NotImplementedException();
    public void MoveIn(int userId, uint roomId, NewcomerRoom room, IReadOnlyList<(ItemDefinition Definition, NewcomerRoomItem Place)> items) => throw new NotImplementedException();
    public void Discard(uint roomId) => throw new NotImplementedException();
}
