using Plus.Communication.Packets.Outgoing.Rooms.Session;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms.Queue;

/// <summary>The line of a full room, and the players who watch the room while they wait.</summary>
/// <param name="letIn">Runs the entry of a player outside the room tick, because an entry waits for the wallet of the player and for the database.</param>
public sealed class RoomQueue(Room room, IRoomEntryService entry, ISettingsManager settings, TimeProvider clock, Action<Action> letIn)
{
    public const string EnabledSetting = "room.queue.enabled";
    public const string MaxWaitingSetting = "room.queue.max_waiting";
    public const string MaxSpectatorsSetting = "room.queue.max_spectators";

    public bool IsOpen => throw new NotImplementedException($"{room}{entry}{settings}{clock}{letIn}");

    public bool HasWaiting => throw new NotImplementedException();

    /// <summary>The clients that see the room without being in it.</summary>
    public IReadOnlyList<GameClient> Spectators => throw new NotImplementedException();

    public void Join(GameClient client, string password, bool isAdmitted) => throw new NotImplementedException();

    public void Change(RoomQueuePlace place, RoomQueueTarget target) => throw new NotImplementedException();

    /// <summary>Shows the line again to a player who opens the room a second time. False when they no longer stand in it.</summary>
    public bool Return(RoomQueuePlace place) => throw new NotImplementedException();

    public bool Leave(RoomQueuePlace place) => throw new NotImplementedException();

    /// <summary>Takes a player out of the line, who then gets this answer. False when they do not stand in it.</summary>
    public bool TurnAway(int userId, CantConnectComposer answer) => throw new NotImplementedException();

    /// <summary>Lets the first players in when there are places, and tells the others where they stand.</summary>
    public void Cycle() => throw new NotImplementedException();

    /// <summary>Ends the line and returns the players who stood in it.</summary>
    public IReadOnlyList<GameClient> Disband() => throw new NotImplementedException();

    /// <summary>Ends the line of a room that closes.</summary>
    public void Close() => throw new NotImplementedException();
}
