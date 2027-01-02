namespace Plus.HabboHotel.Users.Newcomers;

/// <summary>A room that a new player can choose, with its furni.</summary>
public sealed record NewcomerRoom(string Type, string RoomName, string Description, string ModelName, string Wallpaper, string Floor, string Landscape, int UsersMax,
    IReadOnlyList<NewcomerRoomItem> Items);

public sealed record NewcomerRoomItem(string ItemName, int X, int Y, double Z, int Rotation, string WallPosition, string ExtraData);
