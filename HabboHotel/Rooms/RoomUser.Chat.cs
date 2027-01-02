using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Rooms.Chat;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Items.Wired.Speech;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Rooms.PathFinding;
using Plus.HabboHotel.Users;
using Plus.Plugins;

namespace Plus.HabboHotel.Rooms;

public partial class RoomUser
{
    public void Chat(string message, int colour = 0)
    {
        var room = GetRoom();

        if (room == null || !IsBot && Temporary == null || IsPet && room.Behavior.MuteAllPets) {
            return;
        }

        var style = IsPet ? 0 : Temporary != null || colour != 0 ? colour : 2;

        room.SendChat(receiver => new ChatComposer(VirtualId, message, 0, style, receiver),
            user => user.GetClient()?.GetHabbo() is { } habbo && Reaches(habbo), client => client.GetHabbo() is { } habbo && Reaches(habbo));


        room.GetRoomUserManager().TurnHeadsToward(this);

        bool Reaches(Habbo habbo) => Temporary != null || !(IsPet ? habbo.AllowPetSpeech : habbo.AllowBotSpeech);
    }

    /// <summary>
    /// A standing avatar turns its head one step toward a speaking bot or user that is at most two steps from where its body faces, or straight to it when it is one step away.
    /// </summary>
    internal int? LookToward(int x, int y)
    {
        if (IsWalking || Statusses.ContainsKey("sit") || Statusses.ContainsKey("lay")) {
            return null;
        }

        var steps = (Rotation.Calculate(X, Y, x, y) - RotBody + 12) % 8 - 4;

        if (Math.Abs(steps) > 2) {
            return null;
        }

        var head = (RotBody + Math.Sign(steps) + 8) % 8;

        if (RotHead != head) {
            RotHead = head;
            UpdateNeeded = true;
        }

        return head;
    }

    public void HandleSpamTicks()
    {
        if (ChatSpamTicks >= 0) {
            ChatSpamTicks--;

            if (ChatSpamTicks == -1) {
                ChatSpamCount = 0;
            }
        }
    }

    /// <summary>
    /// The chat budget: a bucket of <see cref="ChatBurst"/> lines that gains one line on every <see cref="ChatRefillMilliseconds"/> step of
    /// the clock. A line over the budget is dropped without a mute. Says 600 ms apart all go out; 500 ms apart drop every sixth after the first eight; 400 ms apart drop every third after the first six;
    /// 150 ms apart keep the first three and then one per 600 ms. No flood-control message comes in any of them.
    /// </summary>
    public bool IncrementAndCheckFlood(DateTimeOffset now, out int muteTime)
    {
        muteTime = 0;
        var habbo = GetClient()?.GetHabbo();

        if (habbo == null || !ReferenceEquals(habbo.CurrentRoom, GetRoom())) {
            return false;
        }

        var slot = now.ToUnixTimeMilliseconds() / ChatRefillMilliseconds;

        if (_chatSlot is { } last && slot > last) {
            _chatTokens = (int)Math.Min(ChatBurst, _chatTokens + (slot - last));
        }

        _chatSlot = slot;

        if (_chatTokens < 1) {
            return true;
        }

        _chatTokens--;

        return false;
    }

    public void OnChat(int colour, string message, bool shout, int trackingId = RoomChatPacket.NoTrackingId)
    {
        var room = GetRoom();
        var client = GetClient();
        var habbo = client?.GetHabbo();

        if (room == null || client == null || habbo == null || !ReferenceEquals(habbo.CurrentRoom, room)) {
            return;
        }

        if (room.GetWired().ChatBlockedByCamera(this)) {
            return;
        }

        try {
            if (!room.GetWired().TriggerEvent(WiredBoxType.TriggerUserSays, out var audience, habbo, message, colour, shout ? WiredChatType.Shout : WiredChatType.Talk)) {
                Speak(room, habbo, audience, colour, message, shout, trackingId);
            }
        }
        finally {
            room.GetWired().FinishSpeech();
        }
    }

    /// <summary>The line as the room's word filter lets it through.</summary>
    internal static string RoomFiltered(Room room, Habbo speaker, string message) =>
        room.WordFilterList.Count > 0 && !speaker.Access.Can(PermissionKeys.ChatFilterBypass) ? room.GetFilter().CheckMessage(message) : message;

    /// <summary>A line of this user as the listener reads it. The listener's own word filter leaves their own lines alone.</summary>
    internal string ReadBy(RoomUser listener, string message) =>
        listener == this || listener.GetClient()?.GetHabbo() is not { } reader ? message : reader.WordFilter.Hide(message);

    /// <summary>Whether a line of this user carries to the listener: a tent keeps it inside, and the room limits the distance outside one.</summary>
    internal bool IsInEarshotOf(Room room, RoomUser listener)
    {
        if (GetClient()?.GetHabbo() is { TentId: > 0 } speaker) {
            return listener.GetClient()?.GetHabbo()?.TentId == speaker.TentId;
        }

        return room.ChatDistance <= 0 || Gamemap.TileDistance(X, Y, listener.X, listener.Y) <= room.ChatDistance;
    }

    private void Speak(Room room, Habbo habbo, WiredSpeechAudience? audience, int colour, string message, bool shout, int trackingId)
    {
        // "k 5 " does not fire "k #(a)" and is echoed as "k 5".
        message = message.TrimEnd(' ');
        habbo.HasSpoken = true;
        message = RoomFiltered(room, habbo, message);
        var gesture = _chatEmotions.GetEmotionsForText(message);
        IServerPacket Line(int receiver, string text) => shout
            ? new ShoutComposer(VirtualId, text, gesture, colour, receiver, audience?.IndicatorColour)
            : new ChatComposer(VirtualId, text, gesture, colour, receiver, receiver == VirtualId ? trackingId : RoomChatPacket.NoTrackingId,
                audience?.IndicatorColour);
        IServerPacket Packet(RoomUser receiver) => Line(receiver.VirtualId, ReadBy(receiver, message));
        List<int>? heardBy = room.Plugins is { WantsChat: true } ? [] : null;

        if (habbo.TentId > 0) {
            room.SendToTent(habbo.Id, habbo.TentId, Packet, audience, heardBy);
            var toNotify = room.GetRoomUserManager().GetRoomUsersWithPermission(PermissionKeys.StaffReceiveAlerts);

            if (toNotify.Count > 0) {
                foreach (var user in toNotify) {
                    if (user == null || user.GetClient() is not { } client || client.GetHabbo() is not { } listener ||
                        listener.TentId == habbo.TentId) {
                        continue;
                    }

                    client.Send(new WhisperComposer(VirtualId, $"[Tent Chat] {message}", 0, colour, user.VirtualId));
                }
            }
        }
        else {
            foreach (var user in room.GetRoomUserManager().GetRoomUsers().ToList()) {
                if (user == null || user.GetClient() is not { } client || client.GetHabbo() is not { } listener || listener.IgnoresComponent?.IsIgnored(habbo.Id) == true) {
                    continue;
                }

                if (audience?.Hears(user) == false) {
                    continue;
                }

                if (!IsInEarshotOf(room, user)) {
                    continue;
                }

                client.Send(Packet(user));
                heardBy?.Add(user.HabboId);
            }

            if (audience == null) {
                room.SendSpectatorChat((client, avatar) => Line(avatar, client.GetHabbo()?.WordFilter.Hide(message) ?? message),
                    client => client.GetHabbo()?.IgnoresComponent?.IsIgnored(habbo.Id) != true);
            }

            room.GetRoomUserManager().TurnHeadsToward(this, audience == null ? null : audience.Hears);
        }

        if (shout) {
            foreach (var user in room.GetRoomUserManager().GetUserList().ToList()) {
                if (!user.IsBot) {
                    continue;
                }

                // A placed bot always has its AI; the reaction is skipped only if it does not.
                user.BotAi?.OnUserShout(this, message);
            }
        }
        else {
            foreach (var user in room.GetRoomUserManager().GetUserList().ToList()) {
                if (!user.IsBot) {
                    continue;
                }

                user.BotAi?.OnUserSay(this, message);
            }
        }

        if (heardBy != null) {
            room.Plugins?.PlayerChatted(habbo, room, message, shout ? PluginChatKind.Shout : PluginChatKind.Talk, heardBy: heardBy);
        }
    }
}
