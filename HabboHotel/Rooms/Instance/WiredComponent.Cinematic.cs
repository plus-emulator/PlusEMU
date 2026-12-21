using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Rooms.Furni.Wired;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items.Wired.Cinematic;
using Plus.HabboHotel.Items.Wired.Runtime;

namespace Plus.HabboHotel.Rooms.Instance;

/// <summary>The cinematic camera control of each user, the open cinematic speech cards and the skip and completion answers.</summary>
public partial class WiredComponent
{
    // A viewer has at most this many speech cards open.
    private const int MaxSpeechCards = 20;

    private readonly Lock _cinematicLock = new();
    private readonly Dictionary<int, CinematicViewer> _cinematic = [];
    private readonly Dictionary<int, SpeechVisibility> _speechVisibility = [];
    private readonly Dictionary<WiredRuntimeContext, List<(RoomUser Viewer, CinematicWiredOperation Operation)>> _pendingCinematic =
        new(ReferenceEqualityComparer.Instance);
    private int _speechIds;

    private sealed class CinematicViewer
    {
        public bool Controlled;
        public bool AllowSkip;
        public bool ChatBar;
        public int ZoomBackMs;
        public readonly Dictionary<(int Category, int Id), int> Cards = [];
    }

    private sealed record SpeechVisibility(HashSet<int> Audience, int Colour);

    internal bool IsCameraControlled(RoomUser user)
    {
        lock (_cinematicLock) {
            return !user.IsBot && _cinematic.TryGetValue(user.HabboId, out var viewer) && viewer.Controlled;
        }
    }

    internal void ControlCamera(RoomUser user, int zoomBackMs, bool allowSkip, bool chatBar)
    {
        lock (_cinematicLock) {
            var viewer = Viewer(user.HabboId);
            (viewer.Controlled, viewer.AllowSkip, viewer.ZoomBackMs, viewer.ChatBar) = (true, allowSkip, zoomBackMs, chatBar);
        }
    }

    /// <summary>While Wired controls the camera without the chat bar, the room ignores the user's chat.</summary>
    internal bool ChatBlockedByCamera(RoomUser user)
    {
        lock (_cinematicLock) {
            return !user.IsBot && _cinematic.TryGetValue(user.HabboId, out var viewer) && viewer.Controlled && !viewer.ChatBar;
        }
    }

    /// <summary>Ends the control and closes the speech cards of the user.</summary>
    internal void ReleaseCamera(RoomUser user)
    {
        lock (_cinematicLock) {
            _cinematic.Remove(user.HabboId);
        }
    }

    /// <summary>
    /// Opens or replaces the card of a speaker for a viewer and returns its new speech id. Null when the viewer already has the most
    /// cards open; a replace is always allowed.
    /// </summary>
    internal int? OpenSpeech(RoomUser viewer, (int Category, int Id) speaker)
    {
        lock (_cinematicLock) {
            var cards = Viewer(viewer.HabboId).Cards;

            if (!cards.ContainsKey(speaker) && cards.Count >= MaxSpeechCards) {
                return null;
            }

            return cards[speaker] = ++_speechIds;
        }
    }

    internal void CloseSpeech(RoomUser viewer, (int Category, int Id) speaker)
    {
        lock (_cinematicLock) {
            if (_cinematic.TryGetValue(viewer.HabboId, out var state)) {
                state.Cards.Remove(speaker);
            }
        }
    }

    internal int OpenCinematicSpeeches(RoomUser user)
    {
        lock (_cinematicLock) {
            return _cinematic.TryGetValue(user.HabboId, out var viewer) ? viewer.Cards.Count : 0;
        }
    }

    /// <summary>
    /// Queues one operation for a viewer. After the flash of the stack each viewer gets one packet with its operations in the order
    /// the effects ran.
    /// </summary>
    internal void SendCinematic(WiredRuntimeContext context, RoomUser viewer, CinematicWiredOperation operation)
    {
        if (viewer.IsBot) {
            return;
        }

        lock (_cinematicLock) {
            if (_pendingCinematic.TryGetValue(context, out var pending)) {
                pending.Add((viewer, operation));

                return;
            }

            _pendingCinematic[context] = [(viewer, operation)];
        }

        AfterFlash(() => FlushCinematic(context), context);
    }

    private void FlushCinematic(WiredRuntimeContext context)
    {
        List<(RoomUser Viewer, CinematicWiredOperation Operation)>? pending;

        lock (_cinematicLock) {
            if (!_pendingCinematic.Remove(context, out pending)) {
                return;
            }
        }

        foreach (var group in pending.GroupBy(entry => entry.Viewer)) {
            group.Key.GetClient()?.Send(new CinematicWiredComposer(_room.Id, [.. group.Select(entry => entry.Operation)]));
        }
    }

    internal void SendTraxSample(WiredRuntimeContext context, RoomUser listener, int sampleId) =>
        SendAfterFlash(context, listener, new WiredPlayTraxSoundComposer(_room.Id, sampleId));

    private void SendAfterFlash(WiredRuntimeContext context, RoomUser user, IServerPacket packet)
    {
        if (!user.IsBot && user.GetClient() is { } client) {
            AfterFlash(() => client.Send(packet), context);
        }
    }

    /// <summary>Skip: a controlled user may skip when the box allows it, or when the user can edit Wired and is not in play test mode.</summary>
    internal void SkipCinematicCamera(GameClient session)
    {
        if (session.GetHabbo() is not { } habbo || _room.GetRoomUserManager()?.GetRoomUserByHabbo(habbo.Id) is not { } user) {
            return;
        }

        int zoomBack;

        lock (_cinematicLock) {
            if (!_cinematic.TryGetValue(habbo.Id, out var viewer) || !viewer.Controlled
                || !viewer.AllowSkip && (!Settings.CanModify(session) || habbo.WiredPreferences.PlayTestMode)) {
                return;
            }

            zoomBack = viewer.ZoomBackMs;
            _cinematic.Remove(habbo.Id);
        }

        session.Send(new CinematicWiredComposer(_room.Id, [new(WiredCinematicActions.StopCode, [zoomBack, 0])]));
        WithRoomOwner(true, () => _engine.Mutate(() => _engine.DispatchAtOnce(new(WiredEventKind.CameraSkip)
        {
            Actor = user,
            Visits = _room.GetRoomUserManager()?.Visits ?? int.MaxValue
        })));
        FlushSpeechOutput();
    }

    /// <summary>A viewer's card closed: 0 Next, 1 timeout, 2 cancel. Only the viewer's own open speech counts.</summary>
    internal void CompleteCinematicSpeech(GameClient session, uint roomId, int speechId, int reason)
    {
        if (roomId != _room.Id || reason is < 0 or > 2 || session.GetHabbo() is not { } habbo) {
            return;
        }

        lock (_cinematicLock) {
            if (_cinematic.TryGetValue(habbo.Id, out var viewer)
                && viewer.Cards.FirstOrDefault(card => card.Value == speechId) is { Value: > 0 } card) {
                viewer.Cards.Remove(card.Key);
            }
        }
    }

    /// <summary>Set Speech Visibility: the speech that fired the stack goes only to these users and the speaker, with the indicator colour.</summary>
    internal void LimitSpeech(RoomUser speaker, IEnumerable<RoomUser> audience, int colour)
    {
        lock (_cinematicLock) {
            _speechVisibility[speaker.VirtualId] = new([.. audience.Select(user => user.VirtualId), speaker.VirtualId], colour);
        }
    }

    /// <summary>The audience and colour Set Speech Visibility gave the speech the user just said, once.</summary>
    internal (IReadOnlySet<int> Audience, int Colour)? TakeSpeechVisibility(RoomUser speaker)
    {
        lock (_cinematicLock) {
            return _speechVisibility.Remove(speaker.VirtualId, out var visibility) ? (visibility.Audience, visibility.Colour) : null;
        }
    }

    private void ForgetCinematic(RoomUser user)
    {
        lock (_cinematicLock) {
            if (!user.IsBot) {
                _cinematic.Remove(user.HabboId);
            }

            _speechVisibility.Remove(user.VirtualId);
        }
    }

    private CinematicViewer Viewer(int habboId)
    {
        if (!_cinematic.TryGetValue(habboId, out var viewer)) {
            _cinematic[habboId] = viewer = new();
        }

        return viewer;
    }
}
