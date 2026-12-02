using Plus.Database;
using Plus.HabboHotel.Items;

namespace Plus.HabboHotel.Rooms;

/// <summary>Copies a room for a new owner. It is the hotel's one way to copy a room.</summary>
public interface IRoomCopyService
{
    /// <summary>
    /// Creates a room like the source, with the checks of room creation for the new owner, and copies its furni when asked.
    /// Furni that need linked data are left out, and furni that can be exchanged for currency and limited furni too, unless <paramref name="keepValuables"/> is true.
    /// </summary>
    Task<RoomCopyOutcome> Copy(uint roomId, RoomOwner owner, string name, bool withFurni, bool keepValuables);
}

/// <param name="Found">False when the source room does not exist.</param>
/// <param name="LeftOut">The furni of the source that the copy rules left out.</param>
public readonly record struct RoomCopyOutcome(bool Found, RoomCreationResult Created, int Copied, int LeftOut);

public sealed class RoomCopyService(IRoomManager rooms, IRoomCreationService creation, IItemFactory items, IDatabase database) : IRoomCopyService
{
    public Task<RoomCopyOutcome> Copy(uint roomId, RoomOwner owner, string name, bool withFurni, bool keepValuables) => throw new NotImplementedException();
}
