using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.Core;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Rooms.Games.Teams;
using Plus.HabboHotel.Rooms.PathFinding;
using Plus.Utilities;

namespace Plus.HabboHotel.Rooms;

public partial class RoomUserManager
{
    internal void MarkWiredMove(RoomUser user, int animationMs)
    {
        if (animationMs > 0) {
            user.MarkWiredMove(_clock.GetUtcNow().AddMilliseconds(animationMs));
        }
    }

    public void SerializeStatusUpdates()
    {
        var users = new List<RoomUser>();
        var roomUsers = GetUserList();

        if (roomUsers == null) {
            return;
        }

        var hasViewer = false;
        var now = _clock.GetUtcNow();

        foreach (var user in roomUsers) {
            if (user == null) {
                continue;
            }

            hasViewer |= !user.IsBot && user.GetClient() != null;

            // A wired move's "wf" status lasts through its animation. A sign's "sign" status and the empty one of a one-way gate last one status update.
            if (user.WiredStatusUntil is { } wiredUntil && now > wiredUntil) {
                user.WiredStatusUntil = null;

                if (user.HasStatus("wf")) {
                    user.RemoveStatus("wf");
                    user.UpdateNeeded = true;
                }
            }

            if (user.SignStatusSent) {
                user.SignStatusSent = false;

                if (user.HasStatus("sign") || user.HasStatus("")) {
                    user.RemoveStatus("sign");
                    user.RemoveStatus("");
                    user.UpdateNeeded = true;
                }
            }

            EffectFurni.FaceConsole(user);

            if (!user.UpdateNeeded) {
                continue;
            }

            user.UpdateNeeded = false;
            user.SignStatusSent = user.HasStatus("sign") || user.HasStatus("");
            users.Add(user);
        }

        if (users.Count > 0 && hasViewer) {
            _room.SendPacket(new UserUpdateComposer(RoomUserStatusSnapshot.Capture(users)));
        }

        foreach (var user in users) {
            EffectFurni.AfterStatus(_room, user);
        }

        foreach (var user in roomUsers) {
            user?.FlushBedEffect();
            user?.FlushWiredEffect(_room);
        }
    }

    public void UpdateUserStatusses()
    {
        _room.GetGameMap().Navigation!.RefreshPostures();

        return;
    }

    public void UpdateUserStatus(RoomUser user, bool cyclegameitems)
    {
        if (user == null) {
            return;
        }

        var wasLaying = user.Statusses.ContainsKey("lay");

        try {
            var isBot = user.IsBot;

            if (isBot || user.Temporary != null) {
                cyclegameitems = false;
            }

            UpdateSignStatus(user);
            var itemsOnSquare = _room.GetGameMap().GetAllRoomItemForSquare(user.X, user.Y);
            var model = _room.GetGameMap().Model;
            var walkMagic = _room.GetGameMap().WalkMagicAt(user.X, user.Y);

            if (walkMagic != null) {
                // Height rebinding is callback-free; movement still dispatches the legacy furni hooks.
                user.Statusses.Remove("sit");
                user.Statusses.Remove("lay");
                user.IsSitting = false;
                user.IsLying = false;
                user.Z = walkMagic.GetZ;
                user.UpdateNeeded = true;

                if (!cyclegameitems) {
                    return;
                }
            }

            var hasSeat = walkMagic == null && (model.SqState[user.X, user.Y] == SquareState.Seat || itemsOnSquare.Any(squareItem => squareItem?.Definition?.IsSeat == true));
            var hasBed = walkMagic == null && itemsOnSquare.Any(squareItem => squareItem?.Definition?.InteractionType is InteractionType.Bed or InteractionType.TentSmall);

            if (RoomPosture.ReleaseSit(user.IsSitting, user.Statusses.ContainsKey("sit"), hasSeat)) {
                user.Statusses.Remove("sit");
                user.UpdateNeeded = true;
            }

            if (RoomPosture.ReleaseLay(user.IsLying, user.Statusses.ContainsKey("lay"), hasBed)) {
                user.Statusses.Remove("lay");
                user.UpdateNeeded = true;
            }

            if (user.IsLying || user.IsSitting) {
                return;
            }

            double newZ;

            if (itemsOnSquare != null || itemsOnSquare.Count != 0) {
                if (walkMagic == null && user.RidingHorse && user.IsPet == false) {
                    newZ = _room.GetGameMap().SqAbsoluteHeight(user.X, user.Y, itemsOnSquare.ToList()) + 1;
                }
                else {
                    newZ = _room.GetGameMap().SqAbsoluteHeight(user.X, user.Y, itemsOnSquare.ToList());
                }
            }
            else {
                newZ = 1;
            }

            if (newZ != user.Z) {
                user.Z = newZ;
                user.UpdateNeeded = true;
            }

            if (walkMagic == null && model.SqState[user.X, user.Y] == SquareState.Seat) {
                if (!user.Statusses.ContainsKey("sit")) {
                    user.Statusses.Add("sit", "1.0");
                }

                user.Z = model.SqFloorHeight[user.X, user.Y];
                user.RotHead = model.SqSeatRot[user.X, user.Y];
                user.RotBody = model.SqSeatRot[user.X, user.Y];
                user.UpdateNeeded = true;
            }

            if (itemsOnSquare.Count == 0) {
                user.LastItem = null;
            }

            foreach (var item in itemsOnSquare.ToList()) {
                if (item == null) {
                    continue;
                }

                if (walkMagic == null && item.Definition.IsSeat) {
                    if (!user.Statusses.ContainsKey("sit")) {
                        if (!user.Statusses.ContainsKey("sit")) {
                            user.Statusses.Add("sit", TextHandling.GetString(item.Definition.Height) + " 0");
                        }
                    }

                    user.Z = item.GetZ;
                    user.RotHead = item.Rotation;
                    user.RotBody = item.Rotation;
                    user.UpdateNeeded = true;
                }

                switch (item.Definition.InteractionType) {
                    case InteractionType.Bed:
                    case InteractionType.TentSmall: {
                            if (walkMagic != null) {
                                break;
                            }

                            if (!user.Statusses.ContainsKey("lay")) {
                                user.LieOn(item);
                            }

                            user.Z = item.GetZ;
                            user.RotHead = item.Rotation;
                            user.RotBody = item.Rotation;
                            user.UpdateNeeded = true;
                            break;
                        }
                    case InteractionType.Banzaigategreen:
                    case InteractionType.Banzaigateblue:
                    case InteractionType.Banzaigatered:
                    case InteractionType.Banzaigateyellow: {
                            if (cyclegameitems) {
                                var effectId = Convert.ToInt32(item.Team + 32);
                                var t = user.GetClient().GetHabbo().CurrentRoom.GetTeamManagerForBanzai();

                                if (user.Team == Team.None) {
                                    if (t.CanEnterOnTeam(item.Team)) {
                                        if (user.Team != Team.None) {
                                            t.OnUserLeave(user);
                                        }

                                        user.Team = item.Team;
                                        t.AddUser(user);

                                        if (user.GetClient().GetHabbo().Effects.CurrentEffect != effectId) {
                                            user.GetClient().GetHabbo().Effects.ApplyEffect(effectId);
                                        }
                                    }
                                }
                                else if (user.Team != Team.None && user.Team != item.Team) {
                                    t.OnUserLeave(user);
                                    user.Team = Team.None;
                                    user.GetClient().GetHabbo().Effects.ApplyEffect(0);
                                }
                                else {
                                    //usersOnTeam--;
                                    t.OnUserLeave(user);

                                    if (user.GetClient().GetHabbo().Effects.CurrentEffect == effectId) {
                                        user.GetClient().GetHabbo().Effects.ApplyEffect(0);
                                    }

                                    user.Team = Team.None;
                                }
                                //Item.ExtraData = usersOnTeam.ToString();
                                //Item.UpdateState(false, true);
                            }

                            break;
                        }
                    case InteractionType.FreezeYellowGate:
                    case InteractionType.FreezeRedGate:
                    case InteractionType.FreezeGreenGate:
                    case InteractionType.FreezeBlueGate: {
                            if (cyclegameitems) {
                                var effectId = Convert.ToInt32(item.Team + 39);
                                var t = user.GetClient().GetHabbo().CurrentRoom.GetTeamManagerForFreeze();

                                if (user.Team == Team.None) {
                                    if (t.CanEnterOnTeam(item.Team)) {
                                        if (user.Team != Team.None) {
                                            t.OnUserLeave(user);
                                        }

                                        user.Team = item.Team;
                                        t.AddUser(user);

                                        if (user.GetClient().GetHabbo().Effects.CurrentEffect != effectId) {
                                            user.GetClient().GetHabbo().Effects.ApplyEffect(effectId);
                                        }
                                    }
                                }
                                else if (user.Team != Team.None && user.Team != item.Team) {
                                    t.OnUserLeave(user);
                                    user.Team = Team.None;
                                    user.GetClient().GetHabbo().Effects.ApplyEffect(0);
                                }
                                else {
                                    //usersOnTeam--;
                                    t.OnUserLeave(user);

                                    if (user.GetClient().GetHabbo().Effects.CurrentEffect == effectId) {
                                        user.GetClient().GetHabbo().Effects.ApplyEffect(0);
                                    }

                                    user.Team = Team.None;
                                }
                                //Item.ExtraData = usersOnTeam.ToString();
                                //Item.UpdateState(false, true);
                            }

                            break;
                        }
                    case InteractionType.Banzaitele: {
                            if (user.Statusses.ContainsKey("mv")) {
                                _room.GetGameItemHandler().OnTeleportRoomUserEnter(user, item);
                            }

                            break;
                        }
                    case InteractionType.Effect: {
                            if (user == null) {
                                return;
                            }

                            if (!user.IsBot) {
                                if (item == null || item.Definition == null || user.GetClient() == null || user.GetClient().GetHabbo() == null || user.GetClient().GetHabbo().Effects == null) {
                                    return;
                                }

                                if (item.Definition.EffectId == 0 && user.GetClient().GetHabbo().Effects.CurrentEffect == 0) {
                                    return;
                                }

                                user.GetClient().GetHabbo().Effects.ApplyEffect(item.Definition.EffectId);
                                item.LegacyDataString = "1";
                                item.UpdateState(false, true);
                                item.RequestUpdate(2, true);
                            }

                            break;
                        }
                    case InteractionType.Arrow: {
                            if (user.GoalX == item.GetX && user.GoalY == item.GetY) {
                                if (user == null || user.GetClient() == null || user.GetClient().GetHabbo() == null) {
                                    continue;
                                }

                                var room = user.GetClient().GetHabbo().CurrentRoom;

                                if (room == null) {
                                    return;
                                }

                                if (!ItemTeleporterFinder.IsTeleLinked(item.Id, room, _travelStore)) {
                                    user.UnlockWalking();
                                }
                                else {
                                    var linkedTele = _travelStore.FindLinkedTeleporter(item.Id);
                                    var teleRoomId = ItemTeleporterFinder.GetTeleRoomId(linkedTele, room, _travelStore);

                                    if (teleRoomId == room.RoomId) {
                                        var targetItem = room.GetRoomItemHandler().GetItem(linkedTele);

                                        if (targetItem == null) {
                                            if (user.GetClient() != null) {
                                                user.GetClient().SendWhisper("Hey, that arrow is poorly!");
                                            }

                                            return;
                                        }

                                        room.GetGameMap().TeleportToItem(user, targetItem);
                                    }
                                    else if (teleRoomId != room.RoomId) {
                                        if (user != null && !user.IsBot && user.GetClient() != null && user.GetClient().GetHabbo() != null) {
                                            user.GetClient().GetHabbo().IsTeleporting = true;
                                            user.GetClient().GetHabbo().TeleportingRoomId = teleRoomId;
                                            user.GetClient().GetHabbo().TeleporterId = linkedTele;
                                            user.GetClient().GetHabbo().PrepareRoom(teleRoomId, "");
                                        }
                                    }
                                    else if (_room.GetRoomItemHandler().GetItem(linkedTele) != null) {
                                        user.SetPos(item.GetX, item.GetY, item.GetZ);
                                        user.SetRot(item.Rotation, false);
                                    }
                                    else {
                                        user.UnlockWalking();
                                    }
                                }
                            }

                            break;
                        }
                }
            }

            if (cyclegameitems) {
                if (_room.GotBanzai()) {
                    _room.GetBanzai().OnUserWalk(user);
                }

                if (_room.GotFreeze()) {
                    _room.GetFreeze().OnUserWalk(user);
                }
            }
        }
        catch (Exception e) {
            ExceptionLogger.LogException(e);
        }
        finally {
            if (!wasLaying && user.Statusses.ContainsKey("lay")) {
                _room.GetWired().Dispatch(new(WiredEventKind.AvatarAction) { Actor = user, Action = (int)WiredAvatarAction.Lay });
            }
        }
    }

    internal void UpdateSignStatus(RoomUser user)
    {
        if (user.RecentExpression is { } expression && _clock.GetUtcNow() >= expression.ExpiresAt) {
            user.RecentExpression = null;
        }

        if (user.SignExpiresAt is not { } deadline) {
            return;
        }

        var now = _clock.GetUtcNow();

        if (now < deadline) {
            return;
        }

        user.SignExpiresAt = null;
        user.HeldSign = null;

        if (user.HasStatus("sign")) {
            user.RemoveStatus("sign");
            user.UpdateNeeded = true;
        }
    }
}
