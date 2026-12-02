using Plus.HabboHotel.Permissions;

namespace Plus.HabboHotel.Rooms;

/// <summary>The player who owns a room or gets one. A player who is offline has the access of a player without rights.</summary>
public sealed record RoomOwner(int Id, string Name, int AccountLevel, UserAccess Access);
