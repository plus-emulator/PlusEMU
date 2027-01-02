using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Handshake;
using Plus.Communication.Packets.Outgoing.Rooms.AI.Pets;
using Plus.Communication.Packets.Outgoing.Rooms.Avatar;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.Communication.Packets.Outgoing.Rooms.Permissions;
using Plus.Communication.Packets.Outgoing.Rooms.Session;
using Plus.Core;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.Games.Teams;
using Plus.HabboHotel.Rooms.PathFinding;
using Plus.HabboHotel.Rooms.Trading;

namespace Plus.HabboHotel.Rooms;

public partial class RoomUserManager
{
    public bool AddAvatarToRoom(GameClient session)
    {
        if (_disposed || _room == null) {
            return false;
        }

        if (session == null) {
            return false;
        }

        if (session.GetHabbo().CurrentRoom == null) {
            return false;
        }

        if (_users.Any(u => u.Value.UserId == session.GetHabbo().Id)) {
            return false;
        }

        _room.GetWired()?.VisitorArriving(session.GetHabbo().Id);
        var visit = Interlocked.Increment(ref _primaryPrivateUserId);
        var user = new RoomUser(session.GetHabbo().Id, _room.RoomId, visit - 1, _room, session, _chatEmotions, _rewards) { Visit = visit };
        user.UserId = session.GetHabbo().Id;
        session.GetHabbo().TentId = 0;
        var personalId = user.VirtualId;
        user.InternalRoomId = personalId;
        session.GetHabbo().CurrentRoom = _room;

        user.WiredRoomEntry = WiredRoomEntrySnapshot.Capture(_room, session.GetHabbo());
        var model = _room.GetGameMap().Model;

        if (model == null) {
            return false;
        }

        if (!_room.PetMorphsAllowed && session.GetHabbo().PetId != 0) {
            session.GetHabbo().PetId = 0;
        }

        if (!session.GetHabbo().IsTeleporting && !session.GetHabbo().IsHopping) {
            if (!model.DoorIsValid()) {
                var square = _room.GetGameMap().GetRandomWalkableSquare();
                model.DoorX = square.X;
                model.DoorY = square.Y;
                model.DoorZ = (int)_room.GetGameMap().GetHeightForSquareFromData(square);
            }

            user.InitializePosition(model.DoorX, model.DoorY, model.DoorZ);

            user.SetRot(model.DoorOrientation, false);
        }
        else if (!user.IsBot && (session.GetHabbo().IsTeleporting || session.GetHabbo().IsHopping)) {
            Item? item = null;

            if (session.GetHabbo().IsTeleporting) {
                item = _room.GetRoomItemHandler().GetItem(session.GetHabbo().TeleporterId);
            }
            else if (session.GetHabbo().IsHopping) {
                item = _room.GetRoomItemHandler().GetItem(session.GetHabbo().HopperId);
            }

            if (item != null) {
                if (session.GetHabbo().IsTeleporting && item.Definition.InteractionType == InteractionType.WiredRoomLinker) {
                    user.InitializePosition(item.GetX, item.GetY, item.GetZ);

                    user.SetRot(item.Rotation, false);
                    // Nothing walks the user out of a linker, so the entry ends here (the wired entry snapshot was taken above).
                    session.GetHabbo().IsTeleporting = false;
                    session.GetHabbo().TeleporterId = 0;
                }
                else if (session.GetHabbo().IsTeleporting) {
                    item.LegacyDataString = "2";
                    item.UpdateState(false, true);
                    user.InitializePosition(item.GetX, item.GetY, item.GetZ);

                    user.SetRot(item.Rotation, false);

                    if (session.GetHabbo().TeleporterId != 0) {
                        _rewards.Progress(session, RewardTrackActions.Teleport);
                    }

                    item.InteractingUser2 = session.GetHabbo().Id;
                    item.LegacyDataString = "0";
                    item.UpdateState(false, true);
                }
                else if (session.GetHabbo().IsHopping) {
                    item.LegacyDataString = "1";
                    item.UpdateState(false, true);
                    user.InitializePosition(item.GetX, item.GetY, item.GetZ);

                    user.SetRot(item.Rotation, false);
                    user.AllowOverride = false;
                    item.InteractingUser2 = session.GetHabbo().Id;
                    item.LegacyDataString = "2";
                    item.UpdateState(false, true);
                }
            }
            else {
                user.InitializePosition(model.DoorX, model.DoorY, model.DoorZ - 1);

                user.SetRot(model.DoorOrientation, false);
            }
        }

        if (!_users.TryAdd(personalId, user)) {
            return false;
        }

        AdmitSpawn(user);

        _room.SendUserToOthers(user);

        // A user forwarded by Teleport to Room arrives still glowing and loses the glow as an in-room teleport does after landing.
        if (session.GetHabbo().ForwardArrivalRestoreEffect is { } restore) {
            session.GetHabbo().ForwardArrivalRestoreEffect = null;
            user.ForwardArrivalEffect = (WiredRoomForwarding.ArrivalEffectTicks, restore);
            ApplyArrivalEffect(session, user, WiredRoomForwarding.TeleportEffectId);
        }

        if (ControllerLevel(session) is > 0 and var level) {
            user.SetStatus("flatctrl", level.ToString());
        }

        user.UpdateNeeded = true;

        if (ForcedEntryEffect.For(session.GetHabbo(), _settings) is > 0 and var forcedEffect) {
            ApplyArrivalEffect(session, user, forcedEffect);
        }

        foreach (var bot in _bots.Values.ToList()) {
            if (bot == null || bot.BotAi == null) {
                continue;
            }

            bot.BotAi.OnUserEnterRoom(user);
        }

        if (session.GetHabbo().Id != _room.OwnerId) {
            _rewards.Progress(session, RewardTrackActions.EnterOtherUsersRoom);
        }

        var pendingFollow = session.GetHabbo().PendingFollowRoomId;

        if (pendingFollow != 0) {
            session.GetHabbo().PendingFollowRoomId = 0;

            if (pendingFollow == _room.RoomId) {
                _rewards.Progress(session, RewardTrackActions.FollowFriend);
            }
        }

        return true;
    }

    // The room sees the effect now; the entrant gets its own effect with the room entry, after the room rating.
    private void ApplyArrivalEffect(GameClient session, RoomUser user, int effectId)
    {
        if (session.GetHabbo().Effects is not { } effects) {
            return;
        }

        effects.CurrentEffect = effectId;
        _room.SendPacketToOthers(new AvatarEffectComposer(user.VirtualId, effectId), session);
    }

    private int ControllerLevel(GameClient session)
    {
        if (_room.CheckRights(session, true)) {
            return 4;
        }

        if (_room.IsGroupAdmin(session)) {
            return 3;
        }

        if (_room.CheckRights(session, false)) {
            return 1;
        }

        return _room.CheckRights(session, false, true) ? 2 : 0;
    }

    public void RefreshControllerRights(GameClient session)
    {
        if (GetRoomUserByHabbo(session.GetHabbo().Id) is not { } user) {
            return;
        }

        var level = ControllerLevel(session);
        var previous = user.Statusses.TryGetValue("flatctrl", out var sent) && int.TryParse(sent, out var sentLevel) ? sentLevel : 0;
        user.RemoveStatus("flatctrl");
        user.RemoveStatus("flatctrl 1");
        user.RemoveStatus("flatctrl 3");

        if (level > 0) {
            user.SetStatus("flatctrl", level.ToString());
        }

        user.UpdateNeeded = true;

        if (level != previous) {
            session.Send(level > 0 ? new YouAreControllerComposer(_room.Id, level) : new YouAreNotControllerComposer(_room.Id));
        }

        _room.GetWired()?.SendPermissions(session);
        SendRaidProtection(session);
    }

    public void RefreshAllControllerRights()
    {
        foreach (var user in GetRoomUsers().ToList()) {
            if (user.GetClient() is { } client) {
                RefreshControllerRights(client);
            }
        }
    }

    // The entrant's controller level and Wired permissions follow the room's labels, then YouAreOwner for the owner.
    public void SendEntryRights(GameClient session)
    {
        var level = ControllerLevel(session);

        if (level > 0) {
            session.Send(new YouAreControllerComposer(_room.Id, level));
        }

        _room.GetWired()?.SendPermissions(session);

        if (level == 4) {
            session.Send(new YouAreOwnerComposer(_room.Id));
        }
    }

    public void SendRaidProtection(GameClient session) =>
        session.Send(new RaidProtectionCapabilityComposer(_room.RoomId, Raids.RaidProtectionService.IsOffered(_settings) && CanManageRaidProtection(session)));

    internal bool CanManageRaidProtection(GameClient session) => ControllerLevel(session) >= 3;

    public void RemoveUserFromRoom(GameClient? session, bool nofityUser, bool notifyKick = false, short? closeReason = null)
    {
        RoomUser? removedUser = null;

        try {
            if (_disposed || _room == null) {
                return;
            }

            if (session == null || session.GetHabbo() == null) {
                return;
            }

            var user = GetUserList().FirstOrDefault(candidate => !candidate.IsBot && ReferenceEquals(candidate.GetClient(), session));

            if (user == null) {
                if (GetRoomUserByHabbo(session.GetHabbo().Id) != null || !ReferenceEquals(session.GetHabbo().CurrentRoom, _room)) {
                    return;
                }
            }

            if (notifyKick) {
                session.Send(new GenericErrorComposer(GenericError.KickedFromRoom));
            }

            // Leaving a room, for the hotel view or another room, starts with YouArePlayingGame(false).
            if (user != null) {
                session.Send(new Plus.Communication.Packets.Outgoing.Rooms.Furni.Wired.YouArePlayingGameComposer(false));
            }

            if (nofityUser) {
                session.Send(new CloseConnectionComposer(closeReason));
            }

            if (session.GetHabbo().TentId > 0) {
                session.GetHabbo().TentId = 0;
            }

            session.EndCameraContext();

            if (user != null) {
                _room.GetGameMap().Navigation!.Remove(user);
            }

            if (user != null) {
                _room.IceTagLeave(user);
                _room.GetWired()?.BeforeActorLeaves(user);
            }

            session.GetHabbo().CurrentRoom = null;

            if (user != null) {
                LeaveHorse(user, session);

                if (user.Team != Team.None) {
                    var team = _room.GetTeamManagerForFreeze();

                    if (team != null) {
                        // The user may be in the Banzai team list instead.
                        var banzai = _room.GetTeamManagerForBanzai();
                        (banzai.Has(user) ? banzai : team).OnUserLeave(user);
                        user.Team = Team.None;

                        if (session.GetHabbo().Effects is { CurrentEffect: not 0 } teamEffects) {
                            teamEffects.ApplyEffect(0);
                            // ApplyEffect is skipped when the session already moved on (re-entering the room); the team effect must
                            // still not come back with the next room entry: a teamed owner re-entering gets no avatar effect.
                            teamEffects.CurrentEffect = 0;
                        }
                    }
                }

                if (user.RoomEffect != 0 && session.GetHabbo().Effects is { } roomEffects && roomEffects.CurrentEffect == user.RoomEffect) {
                    roomEffects.CurrentEffect = 0;
                }

                // A football gate outfit belongs to its room: the user's own figure is given back on leaving.
                if (user.FootballGateOutfit is { } outfit && outfit.BaseLook == session.GetHabbo().Look) {
                    user.FootballGateOutfit = null;
                    session.Send(new UserChangeComposer(AvatarChangeSnapshot.Capture(user, true)));
                }

                removedUser = user;
                RemoveRoomUser(user, actorLeavePrepared: true);

                if (user.CurrentItemEffect != ItemEffectType.None) {
                    if (session.GetHabbo().Effects is { } itemEffects) {
                        itemEffects.CurrentEffect = -1;
                    }
                }

                if (user.IsTrading) {
                    Trade? trade = null;

                    if (_room.GetTrading().TryGetTrade(user.TradeId, out trade)) {
                        trade.EndTrade(user.TradeId);
                    }
                }

                //Session.GetHabbo().CurrentRoomId = 0;
                session.GetHabbo().Messenger?.NotifyChangesToFriends();
                _store.RecordExit(_room.RoomId, session.GetHabbo().Id, _clock.GetUtcNow(), _room.UsersNow);
            }
        }
        catch (Exception e) {
            ExceptionLogger.LogException(e);
        }
        finally {
            removedUser?.Dispose();
        }
    }

    private void OnRemove(RoomUser user)
    {
        try {
            var session = user.GetClient();

            if (session == null) {
                return;
            }

            var bots = new List<RoomUser>();

            try {
                foreach (var roomUser in GetUserList().ToList()) {
                    if (roomUser == null) {
                        continue;
                    }

                    if (roomUser.IsBot && !roomUser.IsPet) {
                        if (!bots.Contains(roomUser)) {
                            bots.Add(roomUser);
                        }
                    }
                }
            }
            catch { }

            var petsToRemove = new List<RoomUser>();

            foreach (var bot in bots.ToList()) {
                if (bot == null || bot.BotAi == null) {
                    continue;
                }

                bot.BotAi.OnUserLeaveRoom(session);

                if (bot.IsPet && bot.PetData is { PetId: > 0 } && bot.PetData.OwnerId == user.UserId && !_room.CheckRights(session, true)) {
                    if (!petsToRemove.Contains(bot)) {
                        petsToRemove.Add(bot);
                    }
                }
            }

            foreach (var toRemove in petsToRemove.ToList()) {
                if (toRemove == null) {
                    continue;
                }

                if (session?.GetHabbo()?.Inventory is not { } inventory) {
                    continue;
                }

                if (toRemove.PetData is { } pet && inventory.Pets.AddPet(pet)) {
                    pet.RoomId = 0;
                    pet.PlacedInRoom = false;
                    RemoveBot(toRemove.VirtualId, false);
                }
            }

            _room.GetGameMap().RemoveUserFromMap(user, new(user.X, user.Y));
        }
        catch (Exception e) {
            ExceptionLogger.LogCriticalException(e);
        }
    }

    private bool RemoveRoomUser(RoomUser user, bool detachAfterRemoval = false, bool actorLeavePrepared = false)
    {
        if (!_users.TryGetValue(user.InternalRoomId, out var registered) || !ReferenceEquals(registered, user)) {
            return false;
        }

        // The leaver itself gets no UserRemove; its client drops the whole room.
        var leaver = user.IsBot ? null : user.GetClient();
        var recipients = _room.Viewers.Where(client => !ReferenceEquals(client, leaver)).ToArray();

        if (!_users.TryRemove(new KeyValuePair<int, RoomUser>(user.InternalRoomId, user))) {
            return false;
        }

        try {
            if (!actorLeavePrepared) {
                _room.GetGameMap().Navigation.Remove(user);
            }

            if (!actorLeavePrepared) {
                _room.IceTagLeave(user);
                _room.GetWired()?.BeforeActorLeaves(user);
            }

            _room.GetGameMap().RemoveUserFromMap(user, new(user.X, user.Y));
            EffectFurni.Leave(_room, user);

            try {
                GameClient.SendBroadcast(new UserRemoveComposer(user.VirtualId), recipients);
            }
            catch (Exception error) {
                ExceptionLogger.LogException(error);
            }

            if (user.Temporary == null) {
                _room.GetWired()?.Dispatch(new WiredRuntimeEvent(WiredEventKind.Leave) { Actor = user });
            }

            user.InternalRoomId = -1;

            if (!user.IsBot && user.Temporary == null) {
                _room.Plugins?.PlayerLeftRoom(user, _room);
            }

            OnRemove(user);

            return true;
        }
        finally {
            if (detachAfterRemoval) {
                user.Dispose();
            }
        }
    }

    private void LeaveHorse(RoomUser user, GameClient? session)
    {
        if (!user.RidingHorse || user.IsBot) {
            return;
        }

        var horse = GetRoomUserByVirtualId(user.HorseId);
        user.RidingHorse = false;
        user.HorseId = 0;

        if (session?.GetHabbo()?.Effects is { } effects && effects.CurrentEffect == user.RidingEffect) {
            effects.CurrentEffect = 0;
        }

        if (horse != null) {
            horse.RidingHorse = false;
            horse.HorseId = 0;
            horse.UpdateNeeded = true;
            _room.SendPacket(new PetHorseFigureInformationComposer(PetAppearanceSnapshots.Horse(horse)));
        }
    }

    private void RemoveAbandonedRoomUser(RoomUser user)
    {
        LeaveHorse(user, user.GetClient());

        if (RemoveRoomUser(user, true)) {
            return;
        }

        if (!_users.Values.Any(candidate => ReferenceEquals(candidate, user))) {
            user.Dispose();
        }
    }
}
