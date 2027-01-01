using System.Drawing;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.AI.Speech;
using Plus.HabboHotel.Rooms.PathFinding;
using Plus.HabboHotel.Users.Newcomers.Guide;

namespace Plus.HabboHotel.Rooms;

public partial class RoomUserManager
{
    private const int StepsFromTheDoor = 3;

    private static readonly (int X, int Y)[] StepInDirection = [(0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1)];

    /// <summary>Puts the guide of a player near the door, in place of a guide this player has here already. It is never saved.</summary>
    internal bool AddNewcomerGuide(NewcomerGuideBot guide, string name, string motto, string look, string gender)
    {
        lock (_cycleSync) {
            if (_disposed) {
                return false;
            }

            foreach (var earlier in _bots.Values.Select(user => user.BotAi).OfType<NewcomerGuideBot>().Where(earlier => earlier.PlayerId == guide.PlayerId).ToList()) {
                earlier.Remove();
            }

            var map = _room.GetGameMap();
            var spot = SpotNearTheDoor();
            var speeches = new List<RandomSpeech>();
            var bot = new RoomBot(--_nextTemporaryId, _room.RoomId, "generic", "stand", name, motto, look, spot.X, spot.Y, map.SqAbsoluteHeight(spot.X, spot.Y),
                Rotation.Calculate(spot.X, spot.Y, map.Model.DoorX, map.Model.DoorY), 0, 0, 0, 0, ref speeches, gender, 0, 0, false, 60, false, 0)
            { IsTemporary = true, Skills = [BotSkill.NoPickUp] };
            var user = DeployBot(bot, null, guide);
            map.UpdateUserMovement(spot, spot, user);

            return true;
        }
    }

    private Point SpotNearTheDoor()
    {
        var map = _room.GetGameMap();
        var (stepX, stepY) = StepInDirection[map.Model.DoorOrientation & 7];
        var wanted = new Point(map.Model.DoorX + stepX * StepsFromTheDoor, map.Model.DoorY + stepY * StepsFromTheDoor);

        return map.WalkableSquares().Where(square => square.X > 0 && square.Y > 0 && !map.SquareHasUsers(square.X, square.Y))
            .OrderBy(square => Gamemap.TileDistance(square.X, square.Y, wanted.X, wanted.Y)).ThenBy(square => square.Y).ThenBy(square => square.X)
            .FirstOrDefault(new Point(map.Model.DoorX, map.Model.DoorY));
    }
}
