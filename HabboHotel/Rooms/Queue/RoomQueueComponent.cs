using Plus.Core.Settings;

namespace Plus.HabboHotel.Rooms.Queue;

public sealed class RoomQueueComponent(IRoomEntryService entry, ISettingsManager settings, TimeProvider clock) : IRoomComponent
{
    private RoomQueue? _queue;

    public void Initiate(Room room)
    {
        _queue = new RoomQueue(room, entry, settings, clock, work => _ = Task.Run(work));
        room.SetQueue(_queue);
    }

    public void Initiated() { }

    public void Cycle() => _queue?.Cycle();
}
