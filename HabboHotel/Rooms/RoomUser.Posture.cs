using Plus.Communication.Packets.Outgoing.Rooms.Avatar;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.Plugins;

namespace Plus.HabboHotel.Rooms;

public partial class RoomUser
{
    /// <summary>
    /// A sleeping avatar that talks, waves, signs or dances, or is spoken to by a Show Message, wakes on the next room tick (<paramref name="atRoomTick"/>);
    /// a walk to another tile wakes it at once.
    /// </summary>
    public void UnIdle(bool atRoomTick = false)
    {
        var room = GetRoom();

        if (room == null) {
            return;
        }

        if (!IsBot) {
            var habbo = GetClient()?.GetHabbo();

            if (habbo != null) {
                habbo.TimeAfk = 0;
            }
        }

        IdleTime = 0;

        if (!IsAsleep) {
            return;
        }

        if (atRoomTick) {
            WakePending = true;

            return;
        }

        WakeUp(room);
    }

    /// <summary>The avatar wakes on the next room tick, after an action (see <see cref="UnIdle"/>).</summary>
    public bool WakePending;

    public void CompleteWake()
    {
        if (WakePending && GetRoom() is { } room) {
            WakeUp(room);
        }
    }

    /// <summary>The last Sit (1) or Stand (0) request since the room tick, or -1. The tick applies it and fires the action.</summary>
    internal int PostureRequest = -1;

    /// <summary>A sit that began during a walk stays on until the walk ends.</summary>
    internal bool KeepsSitWhileWalking;

    public void CompletePostureActions()
    {
        var request = Interlocked.Exchange(ref PostureRequest, -1);

        if (request < 0 || GetRoom() is not { } room) {
            return;
        }

        var wasSitting = IsSitting;

        if (request == 1 && !Statusses.ContainsKey("sit")) {
            // Sitting from a diagonal turns the body one step clockwise and the head follows it (3 -> 4, 5 -> 6, 7 -> 0).
            if (RotBody % 2 != 0) {
                RotBody = (RotBody + 1) % 8;
                RotHead = RotBody;
            }

            // Sitting on the floor sends "sit 0.55 1" (sit height, can stand up) and keeps the avatar's Z.
            Statusses.Add("sit", "0.55 1");
            IsSitting = true;
            KeepsSitWhileWalking = IsWalking;
            UpdateNeeded = true;
        }
        else if (request == 0 && IsSitting) {
            Statusses.Remove("sit");
            IsSitting = false;
            KeepsSitWhileWalking = false;
            UpdateNeeded = true;
        }

        if (wasSitting != IsSitting) {
            room.GetWired().Dispatch(new(WiredEventKind.AvatarAction)
            { Actor = this, Action = (int)(IsSitting ? WiredAvatarAction.Sit : WiredAvatarAction.Stand), Code = -1 });
        }
    }

    /// <summary>Puts the avatar to sleep and shows it to the room.</summary>
    internal void FallAsleep(Room room)
    {
        IsAsleep = true;
        room.SendPacket(new SleepComposer(VirtualId, true));
        room.Plugins?.PlayerIdleChanged(this, room, true);
    }

    private void WakeUp(Room room)
    {
        WakePending = false;

        if (!IsAsleep) {
            return;
        }

        IsAsleep = false;
        room.SendPacket(new SleepComposer(VirtualId, false));
        room.Plugins?.PlayerIdleChanged(this, room, false);
        room.GetWired().Dispatch(new(WiredEventKind.AvatarAction) { Actor = this, Action = (int)WiredAvatarAction.Awake });
    }

    /// <summary>
    /// The "wf" status of a wired move lasts as long as the animation of the last move. The first status update after that clears it.
    /// "/flatctrl 4/wf//" goes on the status updates inside the animation. A move without animation sets nothing.
    /// </summary>
    internal DateTimeOffset? WiredStatusUntil { get; set; }

    internal void MarkWiredMove(DateTimeOffset until)
    {
        SetStatus("wf");
        WiredStatusUntil = until;
        UpdateNeeded = true;
    }

    /// <summary>
    /// Set when a status for one update ("sign", or the empty one of a one-way gate) has gone out; the next status update clears it, about 500 ms later.
    /// </summary>
    internal bool SignStatusSent { get; set; }

    internal void ShowSign(int signId, DateTimeOffset expiresAt)
    {
        SetStatus("sign", signId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        SignStatusSent = false;
        HeldSign = signId;
        SignExpiresAt = expiresAt;
        UpdateNeeded = true;
    }

    public bool HasStatus(string key) => Statusses.ContainsKey(key);

    public void RemoveStatus(string key)
    {
        if (HasStatus(key)) {
            Statusses.Remove(key);
        }
    }

    public void SetStatus(string key, string value = "")
    {
        if (Statusses.ContainsKey(key)) {
            Statusses[key] = value;
        }
        else {
            Statusses.Add(key, value);
        }
    }
}
