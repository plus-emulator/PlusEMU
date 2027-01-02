using Plus.Communication.Packets.Outgoing.Navigator;
using Plus.Communication.Packets.Outgoing.Rooms.Chat;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.Communication.Packets.Outgoing.Rooms.FloorPlan;
using Plus.Communication.Packets.Outgoing.Rooms.Queue;
using Plus.Communication.Packets.Outgoing.Rooms.Session;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms.Polls;
using Plus.HabboHotel.Users.Newcomers.Guide;

namespace Plus.HabboHotel.Rooms;

public interface IRoomEntryService
{
    void Enter(GameClient session);

    /// <summary>Shows the room to a player who is not in it and has no avatar there.</summary>
    void Watch(GameClient session, Room room);
}

public sealed class RoomEntryService(IQuestManager quests, TimeProvider clock, IRoomPollService polls, IRoomWordQuizService quizzes,
    IRoomCategoryService? categories = null,
    INewcomerJourneyService? journeys = null) : IRoomEntryService
{
    public void Enter(GameClient session)
    {
        var habbo = session.GetHabbo();
        var room = habbo.CurrentRoom;

        if (room == null) {
            return;
        }

        // The server sends the room data when it opens the room; a repeated or legacy request for it changes nothing.
        if (room.GetRoomUserManager().GetRoomUserByHabbo(habbo.Id) is { } admitted && ReferenceEquals(admitted.GetClient(), session)) {
            return;
        }

        if (!room.GetRoomUserManager().AddAvatarToRoom(session)) {
            room.GetRoomUserManager().RemoveUserFromRoom(session, false);

            return;
        }

        room.SendObjects(session);
        habbo.Messenger?.NotifyChangesToFriends();

        if (habbo.HabboStats is { QuestId: > 0 } stats) {
            quests.QuestReminder(session, stats.QuestId);
        }

        // After the entrant's own Users entry come RoomEntryInfo, RoomEvent, the configuration item states, the Wired environment and the labels, then the controller level, Wired
        // permissions, YouAreOwner, the room rating and the raid protection capability. The trigger-text notice follows the room-enter packet in the same tick.
        SendRoomState(session, room, room.CheckRights(session, true));

        // Plugins hear of the entry when the client has the room, so the client can show what they send.
        if (room.Plugins is { } plugins && room.GetRoomUserManager().GetRoomUserByHabbo(habbo.Id) is { } avatar) {
            plugins.PlayerEnteredRoom(habbo, room, avatar);
        }

        // Enter Room stacks run here, and their flashes come before the controller packets.
        room.GetWired()?.TriggerEvent(WiredBoxType.TriggerRoomEnter, habbo);
        room.GetRoomUserManager().SendEntryRights(session);
        session.Send(new RoomRatingComposer(room.Score, !(habbo.RatedRooms.Contains(room.RoomId) || room.OwnerId == habbo.Id)));

        if (room.GetRoomUserManager().GetRoomUserByHabbo(habbo.Id) is { ShownEffect: > 0 } entrant) {
            session.Send(new Plus.Communication.Packets.Outgoing.Rooms.Avatar.AvatarEffectComposer(entrant.VirtualId, entrant.ShownEffect));
        }

        room.GetRoomUserManager().SendRaidProtection(session);
        var now = clock.GetUtcNow();

        if (habbo.FloodUntil is { } floodUntil && now < floodUntil) {
            session.Send(new FloodControlComposer(RemainingFloodSeconds(now, floodUntil)));
        }

        if (room.OwnerId != habbo.Id) {
            quests.ProgressUserQuest(session, QuestType.SocialVisit);
        }

        polls.Offer(session);
        quizzes.Show(session);
        categories?.AskOwner(room, session);
        journeys?.EnterRoom(session, room);
    }

    public void Watch(GameClient session, Room room)
    {
        session.Send(new YouAreSpectatorComposer(room.Id));
        SendRoomReady(session, room);
        room.SendObjects(session);
        SendRoomState(session, room, false);
        session.Send(new RoomRatingComposer(room.Score, false));
    }

    internal static void SendRoomReady(GameClient session, Room room)
    {
        // The NFT chat styles come before RoomReady, the entry tile right after it.
        session.Send(new UserNftChatStylesComposer());
        session.Send(new RoomReadyComposer(room.RoomId, room.ModelName));

        if (room.GetGameMap()?.Model is { } model) {
            session.Send(new RoomEntryTileComposer(model.DoorX, model.DoorY, model.DoorOrientation));
        }

        if (room.Wallpaper != "0.0") {
            session.Send(new RoomPropertyComposer("wallpaper", room.Wallpaper));
        }

        if (room.Floor != "0.0") {
            session.Send(new RoomPropertyComposer("floor", room.Floor));
        }

        session.Send(new RoomPropertyComposer("landscape", room.Landscape));
    }

    private static void SendRoomState(GameClient session, Room room, bool isOwner)
    {
        session.Send(new RoomEntryInfoComposer(room.RoomId, isOwner));
        room.GetWired()?.SendTriggerTextNotice(session);
        session.Send(new RoomEventComposer(RoomEventSnapshot.Capture(room.Data, room.Promotion)));
        ConfigurationItemStates.SendTo(session, room);
        room.GetWired()?.SendEnvironment(session);
        // WIRED Label bubbles: the full list this user may see, once the room is entered.
        room.GetWired()?.SendLabels(session);
    }

    internal static int RemainingFloodSeconds(DateTimeOffset now, DateTimeOffset floodUntil) =>
        (int)Math.Clamp((long)Math.Ceiling((floodUntil - now).TotalSeconds), 0, int.MaxValue);
}
