using Plus.Communication.Packets.Outgoing.Rooms.Session;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users.Newcomers;

namespace Plus.Communication.Packets.Incoming.Navigator;

internal class FindRandomFriendingRoomEvent : IPacketEvent
{
    private const string LobbySuggestion = "predefined_noob_lobby";
    private readonly IRoomManager _roomManager;
    private readonly INewcomerService _newcomers;

    public FindRandomFriendingRoomEvent(IRoomManager roomManager, INewcomerService newcomers)
    {
        _roomManager = roomManager;
        _newcomers = newcomers;
    }

    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        var suggestion = packet.HasDataRemaining() ? packet.ReadString() : "";
        var roomId = suggestion == LobbySuggestion ? _newcomers.FindLobby() : _roomManager.TryGetRandomLoadedRoom()?.Id;

        if (roomId is { } room) {
            session.Send(new RoomForwardComposer(room));
        }

        return Task.CompletedTask;
    }
}
