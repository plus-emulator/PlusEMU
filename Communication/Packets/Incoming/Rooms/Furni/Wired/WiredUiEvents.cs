using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Chat.Filter;

namespace Plus.Communication.Packets.Incoming.Rooms.Furni.Wired;

/// <summary>[furni id]: the editor asks for the stored window of a UI furni.</summary>
public sealed class WiredUiGetConfigurationEvent : RoomPacketEvent
{
    public override Task Parse(Room room, GameClient session, IIncomingPacket packet) => Task.CompletedTask;
}

/// <summary>The window data block: the editor saves a UI furni. The hotel word filter applies to its texts.</summary>
public sealed class WiredUiUpdateConfigurationEvent(IWordFilterManager wordFilter) : RoomPacketEvent
{
    public override Task Parse(Room room, GameClient session, IIncomingPacket packet) => Task.CompletedTask;
}

/// <summary>[furni id, request id, input name, value]: a user pressed a button or a key of an open window.</summary>
public sealed class WiredUiInputEvent : RoomPacketEvent
{
    public override Task Parse(Room room, GameClient session, IIncomingPacket packet) => Task.CompletedTask;
}

/// <summary>[furni id]: the user closed a window.</summary>
public sealed class WiredUiCloseEvent : RoomPacketEvent
{
    public override Task Parse(Room room, GameClient session, IIncomingPacket packet) => Task.CompletedTask;
}
