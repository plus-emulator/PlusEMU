using System.Diagnostics.CodeAnalysis;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms;

public interface IRoomManager
{
    int Count { get; }
    void OnCycle();
    void CheckHealth(Action<uint?> answer) => throw new NotImplementedException();
    void BlockRoom(uint roomId, DateTimeOffset until) => throw new NotImplementedException();
    void LoadModels();
    IReadOnlyList<RoomModel> GetCreatableModels(Plus.HabboHotel.Permissions.UserAccess access);
    bool LoadModel(string id);
    void ReloadModel(string id);
    bool TryGetModel(string id, [NotNullWhen(true)] out RoomModel? model);
    void UnloadRoom(uint roomId);
    bool TryLoadRoom(uint roomId, [NotNullWhen(true)] out Room? room);
    List<Room> GetPopularRooms(int category, int amount = 50);
    List<Room> GetRecommendedRooms(int amount = 50, int currentRoomId = 0);
    List<Room> GetPopularRatedRooms(int amount = 50);
    List<Room> GetRoomsByCategory(int category, int amount = 50);
    List<Room> GetOnGoingRoomPromotions(int mode, int amount = 50);
    List<Room> GetPromotedRooms(int categoryId, int amount = 50);
    List<Room> GetGroupRooms(int amount = 50);
    List<Room> GetRoomsByIds(List<uint> ids, int amount = 50);
    Room? TryGetRandomLoadedRoom();
    bool TryGetRoom(uint roomId, [NotNullWhen(true)] out Room? room);

    RoomData? CreateRoom(GameClient session, string name, string description, int category, int maxVisitors, int tradeSettings, RoomModel model, string wallpaper = "0.0", string floor = "0.0",
        string landscape = "0.0", int wallthick = 0, int floorthick = 0);

    /// <summary>Creates a room for an owner who may be offline. Null when the name is too short.</summary>
    RoomData? CreateRoom(RoomOwner owner, string name, string description, int category, int maxVisitors, int tradeSettings, RoomModel model, string wallpaper = "0.0", string floor = "0.0",
        string landscape = "0.0", int wallthick = 0, int floorthick = 0);

    ICollection<Room> GetRooms();
    void Dispose();
}
