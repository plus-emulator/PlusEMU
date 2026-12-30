using System.Drawing;
using Plus.Communication.Packets.Outgoing.Rooms.Notifications;
using Plus.Core;
using Plus.HabboHotel.Items.Interactor;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.PathFinding;

namespace Plus.HabboHotel.Items;

public partial class Item
{
    // v2: a refused automatic close keeps its update request, so the gate never stays open for good.
    private void CloseAutomatically(int retryCycles)
    {
        if (GateTransitionService.Apply(this, "0", GateCloseReason.Automatic, persist: false) == GateTransition.Refused) {
            RequestUpdate(retryCycles, false);
        }
    }

    public void ProcessUpdates()
    {
        var room = GetRoom();

        if (room == null) {
            // Detached items leave the update queue, so a later placement can restart them.
            UpdateNeeded = false;
            UpdateCounter = 0;

            return;
        }

        try {
            UpdateCounter--;

            if (UpdateCounter <= 0) {
                UpdateNeeded = false;
                UpdateCounter = 0;
                RoomUser? user = null;
                RoomUser? user2 = null;

                switch (Definition.InteractionType) {
                    case InteractionType.GuildGate: {
                            if (LegacyDataString == "1") {
                                if (GateTransitionService.For(this) != null) {
                                    CloseAutomatically(2);
                                }
                                else if (room.GetRoomUserManager().GetUserForSquare(GetX, GetY) == null) {
                                    LegacyDataString = "0";
                                    UpdateState(false, true);
                                }
                                else {
                                    RequestUpdate(2, false);
                                }
                            }

                            break;
                        }
                    case InteractionType.EffectBox: {
                            // An opened effect box (ItemRedemptionService.OpenEffectBox) is already gone from storage.
                            if (InteractingUser != 0) {
                                room.GetRoomItemHandler().RemoveFurniture(null!, this);
                            }

                            break;
                        }
                    case InteractionType.Effect: {
                            if (LegacyDataString == "1") {
                                if (room.GetRoomUserManager().GetUserForSquare(GetX, GetY) == null) {
                                    LegacyDataString = "0";
                                    UpdateState(false, true);
                                }
                                else {
                                    RequestUpdate(2, false);
                                }
                            }

                            break;
                        }
                    case InteractionType.OneWayGate:
                        InteractorOneWayGate.Continue(this, room);

                        break;
                    case InteractionType.GateVip:
                        user = null;

                        if (InteractingUser > 0) {
                            user = room.GetRoomUserManager().GetRoomUserByHabbo(InteractingUser);
                        }

                        var newY = 0;
                        var newX = 0;

                        if (user != null && user.X == GetX && user.Y == GetY) {
                            if (user.RotBody == 4) {
                                newY = 1;
                            }
                            else if (user.RotBody == 0) {
                                newY = -1;
                            }
                            else if (user.RotBody == 6) {
                                newX = -1;
                            }
                            else if (user.RotBody == 2) {
                                newX = 1;
                            }

                            user.MoveTo(user.X + newX, user.Y + newY);
                            RequestUpdate(1, false);
                        }
                        else if (user != null && (user.Coordinate == SquareBehind || user.Coordinate == SquareInFront)) {
                            user.UnlockWalking();

                            if (GateTransitionService.For(this) != null) {
                                InteractingUser = 0;
                                CloseAutomatically(1);
                            }
                            else {
                                LegacyDataString = "0";
                                InteractingUser = 0;
                                UpdateState(false, true);
                            }
                        }
                        else if (LegacyDataString == "1") {
                            if (GateTransitionService.For(this) != null) {
                                CloseAutomatically(1);
                            }
                            else {
                                LegacyDataString = "0";
                                UpdateState(false, true);
                            }
                        }

                        if (user == null) {
                            InteractingUser = 0;
                        }

                        break;
                    case InteractionType.Hopper: {
                            user = null;
                            user2 = null;
                            var showHopperEffect = false;
                            var keepDoorOpen = false;
                            var pause = 0;

                            // Do we have a primary user that wants to go somewhere?
                            if (InteractingUser > 0) {
                                user = room.GetRoomUserManager().GetRoomUserByHabbo(InteractingUser);

                                // Is this user okay?
                                if (user != null) {
                                    // Is he in the tele?
                                    if (user.Coordinate == Position) {
                                        //Remove the user from the square
                                        user.AllowOverride = false;

                                        if (user.TeleDelay == 0) {
                                            var roomHopId = TravelStore().FindOtherHopperRoom(user.RoomId);
                                            var nextHopperId = TravelStore().FindHopper(roomHopId);

                                            if (!user.IsBot && user.GetClient() is { } hoppingClient &&
                                                hoppingClient.GetHabbo() != null) {
                                                hoppingClient.GetHabbo().IsHopping = true;
                                                hoppingClient.GetHabbo().HopperId = nextHopperId;
                                                hoppingClient.GetHabbo().HoppingRoomId = roomHopId;
                                                room.GetGameMap().Navigation!.Remove(user);

                                                hoppingClient.GetHabbo().PrepareRoom(roomHopId, "");
                                                InteractingUser = 0;
                                            }
                                        }
                                        else {
                                            user.TeleDelay--;
                                            showHopperEffect = true;
                                        }
                                    }
                                    // Is he in front of the tele?
                                    else if (user.Coordinate == SquareInFront) {
                                        user.AllowOverride = false;

                                        keepDoorOpen = true;

                                        // Lock his walking. We're taking control over him. Allow overriding so he can get in the tele.
                                        if (user.IsWalking && (user.GoalX != GetX || user.GoalY != GetY)) {
                                            user.ClearMovement(true);
                                        }

                                        user.CanWalk = false;
                                        user.AllowOverride = false;
                                        user.RequestInteractionStep(room, Position);
                                    }
                                    // Not even near, do nothing and move on for the next user.
                                    else {
                                        InteractingUser = 0;
                                    }
                                }
                                else {
                                    // Invalid user, do nothing and move on for the next user.
                                    InteractingUser = 0;
                                }
                            }

                            if (InteractingUser2 > 0) {
                                user2 = room.GetRoomUserManager().GetRoomUserByHabbo(InteractingUser2);

                                // Is this user okay?
                                if (user2 != null) {
                                    // If so, open the door, unlock the user's walking, and try to push him out in the right direction. We're done with him!
                                    keepDoorOpen = true;
                                    user2.UnlockWalking();
                                    user2.RequestInteractionStep(room, SquareInFront);
                                }

                                // This is a one time thing, whether the user's valid or not.
                                InteractingUser2 = 0;
                            }

                            // Set the new item state, by priority
                            if (keepDoorOpen) {
                                if (LegacyDataString != "1") {
                                    LegacyDataString = "1";
                                    UpdateState(false, true);
                                }
                            }
                            else if (showHopperEffect) {
                                if (LegacyDataString != "2") {
                                    LegacyDataString = "2";
                                    UpdateState(false, true);
                                }
                            }
                            else {
                                if (LegacyDataString != "0") {
                                    if (pause == 0) {
                                        LegacyDataString = "0";
                                        UpdateState(false, true);
                                        pause = 2;
                                    }
                                    else {
                                        pause--;
                                    }
                                }
                            }

                            // We're constantly going!
                            RequestUpdate(1, false);
                            break;
                        }
                    case InteractionType.Teleport when IsLinkedTeleport: {
                            user = null;
                            user2 = null;
                            var keepDoorOpen = false;
                            var showTeleEffect = false;

                            // Do we have a primary user that wants to go somewhere?
                            if (InteractingUser > 0) {
                                user = room.GetRoomUserManager().GetRoomUserByHabbo(InteractingUser);

                                // Is this user okay?
                                if (user != null) {
                                    // Is he in the tele?
                                    if (user.Coordinate == Position) {
                                        //Remove the user from the square
                                        user.AllowOverride = false;

                                        var (teleId, roomId) = TravelStore().FindTravelDestination(Id, room.RoomId);

                                        if (roomId != 0) {
                                            showTeleEffect = true;

                                            // Do we need to tele to the same room or gtf to another?
                                            if (roomId == RoomId) {
                                                var item = room.GetRoomItemHandler().GetItem(teleId);

                                                if (item == null) {
                                                    user.UnlockWalking();
                                                }
                                                else {
                                                    // Set pos
                                                    user.SetPos(item.GetX, item.GetY, item.GetZ);
                                                    user.SetRot(item.Rotation, false);

                                                    if (!user.IsBot && user.GetClient() is { } client) {
                                                        _rewards!.Progress(client, RewardTrackActions.Teleport);
                                                    }

                                                    // Force tele effect update (dirty)
                                                    item.LegacyDataString = "2";
                                                    item.UpdateState(false, true);

                                                    // Set secondary interacting user
                                                    item.InteractingUser2 = InteractingUser;
                                                    InteractingUser = 0;
                                                }
                                            }
                                            else {
                                                if (user.TeleDelay == 0) {
                                                    if (!user.IsBot && user.GetClient() is { } teleportClient &&
                                                        teleportClient.GetHabbo() != null) {
                                                        teleportClient.GetHabbo().IsTeleporting = true;
                                                        teleportClient.GetHabbo().TeleportingRoomId = roomId;
                                                        teleportClient.GetHabbo().TeleporterId = teleId;
                                                        room.GetGameMap().Navigation!.Remove(user);

                                                        teleportClient.GetHabbo().PrepareRoom(roomId, "");
                                                        InteractingUser = 0;
                                                    }
                                                }
                                                else {
                                                    user.TeleDelay--;
                                                    showTeleEffect = true;
                                                }
                                            }

                                            room.GetGameMap().GenerateMaps();
                                        }
                                        else {
                                            // This tele is not linked, so let's gtfo.
                                            user.UnlockWalking();
                                            InteractingUser = 0;
                                        }
                                    }
                                    // Is he in front of the tele?
                                    else if (user.Coordinate == SquareInFront) {
                                        user.AllowOverride = false;

                                        // Open the door
                                        keepDoorOpen = true;

                                        // Lock his walking. We're taking control over him. Allow overriding so he can get in the tele.
                                        if (user.IsWalking && (user.GoalX != GetX || user.GoalY != GetY)) {
                                            user.ClearMovement(true);
                                        }

                                        user.CanWalk = false;
                                        user.AllowOverride = false;
                                        user.RequestInteractionStep(room, Position);
                                    }
                                    // Not even near, do nothing and move on for the next user.
                                    else {
                                        InteractingUser = 0;
                                    }
                                }
                                else {
                                    // Invalid user, do nothing and move on for the next user.
                                    InteractingUser = 0;
                                }
                            }

                            // Do we have a secondary user that wants to get out of the tele?
                            if (InteractingUser2 > 0) {
                                user2 = room.GetRoomUserManager().GetRoomUserByHabbo(InteractingUser2);

                                // Is this user okay?
                                if (user2 != null) {
                                    // If so, open the door, unlock the user's walking, and try to push him out in the right direction. We're done with him!
                                    keepDoorOpen = true;
                                    user2.UnlockWalking();
                                    user2.RequestInteractionStep(room, SquareInFront);
                                }

                                // This is a one time thing, whether the user's valid or not.
                                InteractingUser2 = 0;
                            }

                            // Set the new item state, by priority
                            if (showTeleEffect) {
                                if (LegacyDataString != "2") {
                                    LegacyDataString = "2";
                                    UpdateState(false, true);
                                }
                            }
                            else if (keepDoorOpen) {
                                if (LegacyDataString != "1") {
                                    LegacyDataString = "1";
                                    UpdateState(false, true);
                                }
                            }
                            else {
                                if (LegacyDataString != "0") {
                                    LegacyDataString = "0";
                                    UpdateState(false, true);
                                }
                            }

                            // We're constantly going!
                            RequestUpdate(1, false);
                            break;
                        }
                    case InteractionType.Bottle:
                        LegacyDataString = Random.Shared.Next(0, 8).ToString();
                        UpdateState();
                        break;
                    case InteractionType.Dice: {
                            var numbers = new[] { "1", "2", "3", "4", "5", "6" };

                            if (LegacyDataString == "-1") {
                                LegacyDataString = RandomizeStrings(numbers)[0];
                            }

                            UpdateState();
                        }
                        break;
                    case InteractionType.HabboWheel:
                        // The client stops the wheel on results 1 to 10.
                        LegacyDataString = Random.Shared.Next(1, 11).ToString();
                        UpdateState();
                        break;
                    case InteractionType.LoveShuffler:
                        if (LegacyDataString == "0") {
                            LegacyDataString = Random.Shared.Next(1, 5).ToString();
                            RequestUpdate(20, false);
                        }
                        else if (LegacyDataString != "-1") {
                            LegacyDataString = "-1";
                        }

                        UpdateState(false, true);
                        break;
                    case InteractionType.Alert:
                        if (LegacyDataString == "1") {
                            LegacyDataString = "0";
                            UpdateState(false, true);
                        }

                        break;
                    case InteractionType.Scoreboard: {
                            if (string.IsNullOrEmpty(LegacyDataString)) {
                                break;
                            }

                            var seconds = 0;

                            try {
                                seconds = int.Parse(LegacyDataString);
                            }
                            catch { }

                            if (seconds > 0) {
                                if (InteractionCountHelper == 1) {
                                    seconds--;
                                    InteractionCountHelper = 0;
                                    LegacyDataString = seconds.ToString();
                                    UpdateState();
                                }
                                else {
                                    InteractionCountHelper++;
                                }

                                UpdateCounter = 1;
                            }
                            else {
                                UpdateCounter = 0;
                            }

                            break;
                        }
                    case InteractionType.Banzaicounter: {
                            if (WiredCounterController.Recognizes(this)) {
                                break;
                            }

                            if (string.IsNullOrEmpty(LegacyDataString)) {
                                break;
                            }

                            var seconds = 0;

                            try {
                                seconds = int.Parse(LegacyDataString);
                            }
                            catch { }

                            if (seconds > 0) {
                                if (InteractionCountHelper == 1) {
                                    seconds--;
                                    InteractionCountHelper = 0;

                                    if (room.GetBanzai().IsBanzaiActive) {
                                        LegacyDataString = seconds.ToString();
                                        UpdateState();
                                    }
                                    else {
                                        break;
                                    }
                                }
                                else {
                                    InteractionCountHelper++;
                                }

                                UpdateCounter = 1;
                            }
                            else {
                                UpdateCounter = 0;
                                room.GetBanzai().BanzaiEnd();
                            }

                            break;
                        }
                    case InteractionType.Banzaitele: {
                            LegacyDataString = string.Empty;
                            UpdateState();
                            break;
                        }
                    case InteractionType.Banzaipuck: {
                            if (InteractionCount > 4) {
                                InteractionCount++;
                                UpdateCounter = 1;
                            }
                            else {
                                InteractionCount = 0;
                                UpdateCounter = 0;
                            }

                            break;
                        }
                    case InteractionType.FreezeTile: {
                            if (InteractingUser > 0) {
                                room.GetFreeze().OnFreezeTiles(this, FreezePowerUp);
                                InteractingUser = 0;
                                InteractionCountHelper = 0;
                            }

                            break;
                        }
                    case InteractionType.Counter: {
                            if (WiredCounterController.Recognizes(this)) {
                                break;
                            }

                            if (string.IsNullOrEmpty(LegacyDataString)) {
                                break;
                            }

                            var seconds = 0;

                            try {
                                seconds = int.Parse(LegacyDataString);
                            }
                            catch { }

                            if (seconds > 0) {
                                if (InteractionCountHelper == 1) {
                                    seconds--;
                                    InteractionCountHelper = 0;

                                    if (room.GetSoccer().GameIsStarted) {
                                        LegacyDataString = seconds.ToString();
                                        UpdateState();
                                    }
                                    else {
                                        break;
                                    }
                                }
                                else {
                                    InteractionCountHelper++;
                                }

                                UpdateCounter = 1;
                            }
                            else {
                                UpdateNeeded = false;
                                room.GetSoccer().StopGame();
                            }

                            break;
                        }
                    case InteractionType.Freezetimer: {
                            if (WiredCounterController.Recognizes(this)) {
                                break;
                            }

                            if (string.IsNullOrEmpty(LegacyDataString)) {
                                break;
                            }

                            var seconds = 0;

                            try {
                                seconds = int.Parse(LegacyDataString);
                            }
                            catch { }

                            if (seconds > 0) {
                                if (InteractionCountHelper == 1) {
                                    seconds--;
                                    InteractionCountHelper = 0;

                                    if (room.GetFreeze().GameIsStarted) {
                                        LegacyDataString = seconds.ToString();
                                        UpdateState();
                                    }
                                    else {
                                        break;
                                    }
                                }
                                else {
                                    InteractionCountHelper++;
                                }

                                UpdateCounter = 1;
                            }
                            else {
                                UpdateNeeded = false;
                                room.GetFreeze().StopGame();
                            }

                            break;
                        }
                    case InteractionType.PressurePad: {
                            LegacyDataString = "1";
                            UpdateState();
                            break;
                        }
                    case InteractionType.WiredSelector:
                    case InteractionType.WiredAddon:
                    case InteractionType.WiredVariable:
                    case InteractionType.WiredEffect:
                    case InteractionType.WiredTrigger:
                    case InteractionType.WiredCondition: {
                            if (LegacyDataString == "1") {
                                LegacyDataString = "0";
                                UpdateState(false, true);
                            }
                        }
                        break;
                    case InteractionType.Cannon: {
                            if (LegacyDataString != "1") {
                                break;
                            }

                            var targetStart = Position;
                            var targetSquares = new List<Point>();

                            switch (Rotation) {
                                case 0: {
                                        targetStart = new(GetX - 1, GetY);

                                        if (!targetSquares.Contains(targetStart)) {
                                            targetSquares.Add(targetStart);
                                        }

                                        for (var I = 1; I <= 3; I++) {
                                            var targetSquare = new Point(targetStart.X - I, targetStart.Y);

                                            if (!targetSquares.Contains(targetSquare)) {
                                                targetSquares.Add(targetSquare);
                                            }
                                        }

                                        break;
                                    }
                                case 2: {
                                        targetStart = new(GetX, GetY - 1);

                                        if (!targetSquares.Contains(targetStart)) {
                                            targetSquares.Add(targetStart);
                                        }

                                        for (var I = 1; I <= 3; I++) {
                                            var targetSquare = new Point(targetStart.X, targetStart.Y - I);

                                            if (!targetSquares.Contains(targetSquare)) {
                                                targetSquares.Add(targetSquare);
                                            }
                                        }

                                        break;
                                    }
                                case 4: {
                                        targetStart = new(GetX + 2, GetY);

                                        if (!targetSquares.Contains(targetStart)) {
                                            targetSquares.Add(targetStart);
                                        }

                                        for (var I = 1; I <= 3; I++) {
                                            var targetSquare = new Point(targetStart.X + I, targetStart.Y);

                                            if (!targetSquares.Contains(targetSquare)) {
                                                targetSquares.Add(targetSquare);
                                            }
                                        }

                                        break;
                                    }
                                case 6: {
                                        targetStart = new(GetX, GetY + 2);

                                        if (!targetSquares.Contains(targetStart)) {
                                            targetSquares.Add(targetStart);
                                        }

                                        for (var I = 1; I <= 3; I++) {
                                            var targetSquare = new Point(targetStart.X, targetStart.Y + I);

                                            if (!targetSquares.Contains(targetSquare)) {
                                                targetSquares.Add(targetSquare);
                                            }
                                        }

                                        break;
                                    }
                            }

                            if (targetSquares.Count > 0) {
                                foreach (var square in targetSquares.ToList()) {
                                    var affectedUsers = room.GetGameMap().GetRoomUsers(square).ToList();

                                    if (affectedUsers == null || affectedUsers.Count == 0) {
                                        continue;
                                    }

                                    foreach (var target in affectedUsers) {
                                        if (target == null || target.IsBot || target.IsPet) {
                                            continue;
                                        }

                                        var targetClient = target.GetClient();

                                        if (targetClient == null || targetClient.GetHabbo() == null) {
                                            continue;
                                        }

                                        if (room.CheckRights(targetClient, true)) {
                                            continue;
                                        }

                                        target.ApplyEffect(4);
                                        targetClient.Send(new RoomNotificationComposer("Kicked from room", "You were hit by a cannonball!", "room_kick_cannonball", ""));
                                        target.ApplyEffect(0);
                                        room.GetRoomUserManager().RemoveUserFromRoom(targetClient, true);
                                    }
                                }
                            }

                            LegacyDataString = "2";
                            UpdateState(false, true);
                        }
                        break;
                }
            }
        }
        catch (Exception e) {
            ExceptionLogger.LogException(e);
        }
    }

    public static string[] RandomizeStrings(string[] arr)
    {
        var list = new List<KeyValuePair<int, string>>();

        // Add all strings from array
        // Add new random int each time
        foreach (var s in arr) {
            list.Add(new(Random.Shared.Next(), s));
        }

        // Sort the list by the random number
        var sorted = from item in list
                     orderby item.Key
                     select item;
        // Allocate new string array
        var result = new string[arr.Length];
        // Copy values to array
        var index = 0;

        foreach (var pair in sorted) {
            result[index] = pair.Value;
            index++;
        }

        // Return copied array
        return result;
    }

    public void RequestUpdate(int cycles, bool setUpdate)
    {
        UpdateCounter = cycles;

        if (setUpdate) {
            UpdateNeeded = true;
        }
    }
}
