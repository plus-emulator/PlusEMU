using System.Drawing;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms.PathFinding;
using Plus.Plugins;

namespace Plus.HabboHotel.Rooms;

public partial class RoomUser
{
    public Point SquareInFront
    {
        get
        {
            var sq = new Point(X, Y);

            if (RotBody == 0) {
                sq.Y--;
            }
            else if (RotBody == 2) {
                sq.X++;
            }
            else if (RotBody == 4) {
                sq.Y++;
            }
            else if (RotBody == 6) {
                sq.X--;
            }

            return sq;
        }
    }

    public Point SquareBehind
    {
        get
        {
            var sq = new Point(X, Y);

            if (RotBody == 0) {
                sq.Y++;
            }
            else if (RotBody == 2) {
                sq.X--;
            }
            else if (RotBody == 4) {
                sq.Y--;
            }
            else if (RotBody == 6) {
                sq.X++;
            }

            return sq;
        }
    }

    public Point SquareLeft
    {
        get
        {
            var sq = new Point(X, Y);

            if (RotBody == 0) {
                sq.X++;
            }
            else if (RotBody == 2) {
                sq.Y--;
            }
            else if (RotBody == 4) {
                sq.X--;
            }
            else if (RotBody == 6) {
                sq.Y++;
            }

            return sq;
        }
    }

    public Point SquareRight
    {
        get
        {
            var sq = new Point(X, Y);

            if (RotBody == 0) {
                sq.X--;
            }
            else if (RotBody == 2) {
                sq.Y++;
            }
            else if (RotBody == 4) {
                sq.X++;
            }
            else if (RotBody == 6) {
                sq.Y--;
            }

            return sq;
        }
    }

    public void ClearMovement(bool update)
    {
        GetRoom()?.GetGameMap().Navigation.Cancel(this);
    }

    public void MoveTo(Point c)
    {
        MoveTo(c.X, c.Y);
    }

    public void MoveTo(int pX, int pY, bool pOverride)
    {
        GetRoom()?.GetGameMap().Navigation.Move(this, pX, pY, IsBot ? MoveOrigin.Bot : MoveOrigin.User,
                        TeleportEnabled ? MoveFlags.Teleport : MoveFlags.None);
    }

    public void MoveTo(int pX, int pY)
    {
        MoveTo(pX, pY, false);
    }

    // Walks to the item's approach tile; under v2 with approach_auto_interact the arrival starts the interaction.
    public void ApproachItem(Item item, int actionKind, Point? approachTile = null)
    {
        ApproachRequests++;
        var room = GetRoom();

        if (room == null) {
            return;
        }

        var front = approachTile ?? item.SquareInFront;

        if (!MayWalkTo(front.X, front.Y)) {
            return;
        }

        if (!IsBot && !TeleportEnabled && room.GetGameMap()?.Navigation is { Settings.ApproachAutoInteract: true } navigation
            && navigation.DescribeApproach(item, actionKind) is { } approach) {
            navigation.Move(this, front.X, front.Y, MoveOrigin.User, MoveFlags.None, approach);
        }
        else {
            MoveTo(front);
        }
    }

    /// <summary>Counts the clicks that sent the avatar to a furni, so a use can tell such a click from a use.</summary>
    internal int ApproachRequests { get; private set; }

    /// <summary>Starts a walk that the player asked for with a click on a furni. A plugin may stop it, like a walk to a clicked tile.</summary>
    public void WalkOnRequest(Point target)
    {
        ApproachRequests++;

        if (WalkingToHorse == null && MayWalkTo(target.X, target.Y)) {
            MoveTo(target);
        }
    }

    private bool MayWalkTo(int x, int y) =>
        IsBot || GetRoom() is not { Plugins: { } plugins } room || GetClient()?.GetHabbo() is not { } habbo || plugins.PlayerWalkRequested(habbo, room, X, Y, x, y);

    public void MoveTo(int x, int y, MoveOrigin origin, MoveFlags flags = MoveFlags.None)
    {
        GetRoom()?.GetGameMap().Navigation.Move(this, x, y, origin, flags);
    }

    internal void InitializePosition(int x, int y, double z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public void UnlockWalking()
    {
        AllowOverride = false;
        CanWalk = true;
    }


    public void SetPos(int pX, int pY, double pZ)
    {
        GetRoom()?.GetGameMap().Navigation.ForcePlace(this, pX, pY, pZ, ForceResolution.ExactZ);
    }

    /// <summary>Turns a standing avatar to face a tile, the way a look-at does. Returns false when it cannot turn.</summary>
    internal bool TurnToward(int x, int y)
    {
        if (x == X && y == Y || IsWalking || RidingHorse) {
            return false;
        }

        SetRot(Rotation.Calculate(X, Y, x, y), false);
        UpdateNeeded = true;

        return true;
    }

    public void SetRot(int rotation, bool headOnly)
    {
        if (Statusses.ContainsKey("lay") || IsWalking) {
            return;
        }

        var diff = RotBody - rotation;
        RotHead = RotBody;

        if (Statusses.ContainsKey("sit") || headOnly) {
            if (RotBody == 2 || RotBody == 4) {
                if (diff > 0) {
                    RotHead = RotBody - 1;
                }
                else if (diff < 0) {
                    RotHead = RotBody + 1;
                }
            }
            else if (RotBody == 0 || RotBody == 6) {
                if (diff > 0) {
                    RotHead = RotBody - 1;
                }
                else if (diff < 0) {
                    RotHead = RotBody + 1;
                }
            }
        }
        else if (diff <= -2 || diff >= 2) {
            RotHead = rotation;
            RotBody = rotation;
        }
        else {
            RotHead = rotation;
        }

        UpdateNeeded = true;
    }
}
