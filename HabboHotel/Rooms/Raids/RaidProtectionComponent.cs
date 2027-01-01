namespace Plus.HabboHotel.Rooms.Raids;

public sealed class RaidProtectionComponent(IRaidProtectionService raids) : IRoomComponent
{
    private Room? _room;

    public void Initiate(Room room) => _room = room;

    public void Initiated()
    {
        if (_room != null) {
            raids.Load(_room);
        }
    }
}
