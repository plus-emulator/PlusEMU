namespace Plus.HabboHotel.Rooms;

/// <summary>A room had no time for work from outside.</summary>
public sealed class RoomBusyException(uint roomId) : Exception($"The room {roomId} did not come free in time.");
