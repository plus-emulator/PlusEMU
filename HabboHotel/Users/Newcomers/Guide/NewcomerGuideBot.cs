using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.PathFinding;

namespace Plus.HabboHotel.Users.Newcomers.Guide;

/// <summary>The guide in the room. It stays with one player, faces them, and walks out when its day is over.</summary>
public sealed class NewcomerGuideBot(int playerId) : BotAi
{
    // Enough to cross a room; a guide that cannot reach the door is gone after this time.
    private const int LongestWalkTicks = 40;

    private volatile int _ticksToLeave;

    public int PlayerId => playerId;

    public NewcomerGuideVisit? Visit { get; set; }

    /// <summary>Called when the player leaves the room before the guide.</summary>
    public Action? PlayerLeft { get; set; }

    public void Leave() => _ticksToLeave = LongestWalkTicks;

    /// <summary>Takes the guide out of the room at once.</summary>
    public void Remove()
    {
        if (GetRoom() is not { } room || GetRoomUser() is not { } self) {
            return;
        }

        room.GetGameMap().RemoveUserFromMap(self, self.Coordinate);
        room.GetRoomUserManager().RemoveBot(self.VirtualId, false);
    }

    public override void OnTimerTick()
    {
        if (GetRoom() is not { } room || GetRoomUser() is not { } self) {
            return;
        }

        if (room.GetRoomUserManager().GetRoomUserByHabbo(playerId) is not { } player) {
            Remove();
        }
        else if (_ticksToLeave > 0) {
            WalkOut(room, self);
        }
        else {
            Face(self, player);
            Visit?.Tick();
        }
    }

    public override void OnUserLeaveRoom(GameClient client)
    {
        if (client?.GetHabbo()?.Id == playerId) {
            PlayerLeft?.Invoke();
        }
    }

    public override void OnSelfEnterRoom() { }

    public override void OnSelfLeaveRoom(bool kicked) { }

    public override void OnUserEnterRoom(RoomUser user) { }

    public override void OnUserSay(RoomUser user, string message) { }

    public override void OnUserShout(RoomUser user, string message) { }

    private void WalkOut(Room room, RoomUser self)
    {
        var model = room.GetGameMap().Model;

        if (--_ticksToLeave == 0 || self.X == model.DoorX && self.Y == model.DoorY) {
            Remove();
        }
        else if (!self.IsWalking) {
            self.MoveTo(model.DoorX, model.DoorY);
        }
    }

    private static void Face(RoomUser self, RoomUser player)
    {
        if (self.IsWalking || self.X == player.X && self.Y == player.Y) {
            return;
        }

        var rotation = Rotation.Calculate(self.X, self.Y, player.X, player.Y);

        if (self.RotBody != rotation) {
            self.SetRot(rotation, false);
            self.UpdateNeeded = true;
        }
    }
}
