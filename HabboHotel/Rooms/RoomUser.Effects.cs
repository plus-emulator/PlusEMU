using Plus.Communication.Packets.Outgoing.Rooms.Avatar;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.Utilities;

namespace Plus.HabboHotel.Rooms;

public partial class RoomUser
{
    public void ApplyEffect(int effectId) => ApplyEffect(effectId, 0);

    public void ApplyEffect(int effectId, int delay)
    {
        RoomEffect = 0;
        var room = GetRoom();

        if (room == null) {
            return;
        }

        if (IsBot || Temporary != null) {
            _botEffect = effectId;
            ShowEffect(room, effectId, delay);

            return;
        }

        var effects = GetClient()?.GetHabbo()?.Effects;

        if (effects == null) {
            return;
        }

        effects.ApplyEffect(effectId, delay);
    }


    private enum BedEffectState
    {
        None, Waiting, Due, Given
    }
    private BedEffectState _bedEffect;

    /// <summary>Lays the user on a bed. A bed with an effect gives it on the next room tick, and the user keeps it after getting up.</summary>
    internal void LieOn(Item bed)
    {
        var effect = bed.Definition.EffectId;
        SetStatus("lay", $"{TextHandling.GetString(bed.Definition.Height)} {(effect > 0 ? effect.ToString() : "null")}");

        if (_bedEffect == BedEffectState.None && effect > 0 && !IsBot) {
            _bedEffect = BedEffectState.Waiting;
        }
    }

    internal void FlushBedEffect()
    {
        if (_bedEffect == BedEffectState.None) {
            return;
        }

        if (!Statusses.TryGetValue("lay", out var lay)) {
            _bedEffect = BedEffectState.None;
        }
        else if (_bedEffect == BedEffectState.Waiting) {
            _bedEffect = BedEffectState.Due;
        }
        else if (_bedEffect == BedEffectState.Due) {
            _bedEffect = BedEffectState.Given;

            if (int.TryParse(lay.Split(' ')[^1], out var effect) && CurrentEffect != effect) {
                ApplyEffect(effect);
            }
        }
    }

    /// <summary>The effect a Wired box gave the user in this room, or 0. It goes away when the user leaves the room.</summary>
    public int WiredEffect { get; private set; }

    /// <summary>
    /// The effect the user should wear: the Wired effect hides the user's own effect, and water, a Wired freeze and a teleport glow hide the
    /// Wired effect.
    /// </summary>
    public int VisibleEffect => WiredEffect > 0 && !WearsTopEffect() ? WiredEffect : CurrentEffect;

    /// <summary>The effect the room has been told about.</summary>
    internal int ShownEffect => _shownEffect ?? CurrentEffect;

    /// <summary>Gives or removes the Wired effect. The room sees it on the next room tick, after the status updates.</summary>
    public bool SetWiredEffect(int effectId)
    {
        if (IsPet || WiredEffect == effectId) {
            return false;
        }

        lock (_effectLock) {
            _shownEffect ??= CurrentEffect;
            WiredEffect = effectId;
            _wiredEffectPending = true;
        }

        return true;
    }

    internal void FlushWiredEffect(Room room)
    {
        lock (_effectLock) {
            if (_shownEffect is not { } shown) {
                return;
            }

            var visible = VisibleEffect;
            _wiredEffectPending = false;
            _shownEffect = WiredEffect > 0 ? visible : null;

            if (Math.Max(visible, 0) != Math.Max(shown, 0)) {
                room.SendPacket(new AvatarEffectComposer(VirtualId, visible));
            }
        }
    }

    /// <summary>Shows a change of an effect that is not the Wired effect. Nothing is sent while the Wired effect hides it.</summary>
    internal void ShowEffect(Room room, int effectId, int delay)
    {
        lock (_effectLock) {
            if (_shownEffect is not { } shown) {
                room.SendPacket(new AvatarEffectComposer(VirtualId, effectId, delay));

                return;
            }

            var visible = VisibleEffect;

            // A new Wired effect waits for its room tick.
            if (Math.Max(visible, 0) == Math.Max(shown, 0) || _wiredEffectPending && WiredEffect > 0 && visible == WiredEffect) {
                return;
            }

            _shownEffect = visible;
            room.SendPacket(new AvatarEffectComposer(VirtualId, visible, delay));
        }
    }

    private bool WearsTopEffect()
    {
        if (SwimEffects.Contains(CurrentEffect) || CurrentEffect == WiredRoomForwarding.TeleportEffectId) {
            return true;
        }

        return GetRoom() is { } room
            && (WiredTemporaryEffects.For(room).Shows(this, CurrentEffect) || WiredAvatarState.For(room).ShowsFreezeEffect(this));
    }
}
