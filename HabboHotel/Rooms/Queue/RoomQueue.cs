using System.Collections.Immutable;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Rooms.Queue;
using Plus.Communication.Packets.Outgoing.Rooms.Session;
using Plus.Core;
using Plus.Core.Settings;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Subscriptions;

namespace Plus.HabboHotel.Rooms.Queue;

/// <summary>The line of a full room, and the players who watch the room while they wait.</summary>
/// <param name="letIn">Runs the entry of a player outside the room tick, because an entry waits for the wallet of the player and for the database.</param>
public sealed class RoomQueue(Room room, IRoomEntryService entry, ISettingsManager settings, TimeProvider clock, Action<Action> letIn)
{
    public const string EnabledSetting = "room.queue.enabled";
    public const string MaxWaitingSetting = "room.queue.max_waiting";
    public const string MaxSpectatorsSetting = "room.queue.max_spectators";

    // Each start of the watching sends the whole room.
    private static readonly TimeSpan WatchInterval = TimeSpan.FromSeconds(3);

    // RoomQueuePlace.EntrySync is always taken before this one. Nothing waits while it is held, so the room tick may take it.
    private readonly Lock _sync = new();
    private readonly WaitingLine<RoomQueuePlace> _visitors = new();
    private readonly WaitingLine<RoomQueuePlace> _spectatorLine = new();
    private ImmutableArray<RoomQueuePlace> _watching = [];
    private volatile IReadOnlyList<GameClient> _spectators = [];
    private volatile bool _hasWaiting;
    private int _entering;
    private bool _isClosed;

    public uint RoomId => room.Id;

    public bool IsOpen => settings.GetOptionalValue(EnabledSetting) is null or "1" && MaxWaiting > 0;

    /// <summary>Whether somebody stands in the line or is on the way from it into the room.</summary>
    public bool HasWaiting => _hasWaiting;

    /// <summary>The clients that see the room without being in it.</summary>
    public IReadOnlyList<GameClient> Spectators => _spectators;

    private int MaxWaiting => Read(MaxWaitingSetting, 100);

    private int MaxSpectators => Read(MaxSpectatorsSetting, 25);

    /// <summary>False when the player gets no place. Their client knows why.</summary>
    public bool Join(GameClient client, string password, bool isAdmitted)
    {
        var habbo = client.GetHabbo();
        var place = new RoomQueuePlace(this, client, password, isAdmitted, ClubAccess.LevelFor(habbo.Access) > 0);
        RoomQueueError error;

        lock (_sync) {
            if (!_isClosed && _visitors.HasRoomFor(MaxWaiting)) {
                _visitors.Add(place, place.IsClubMember);
                _hasWaiting = true;
                habbo.QueuePlace = place;
                Show(place);

                return true;
            }

            error = _isClosed ? RoomQueueError.RoomClosed : RoomQueueError.LineFull;
        }

        Refuse(client, new CantConnectComposer(error));

        return false;
    }

    public void Change(RoomQueuePlace place, RoomQueueTarget target)
    {
        lock (place.EntrySync) {
            bool startsWatching;

            lock (_sync) {
                if (!_visitors.Waiting.Contains(place)) {
                    return;
                }

                if (target == RoomQueueTarget.Visitors) {
                    ReturnToLine(place);
                }
                else if (place.Target != RoomQueueTarget.Spectators && MaxSpectators > 0) {
                    place.Target = RoomQueueTarget.Spectators;
                    _spectatorLine.Add(place, place.IsClubMember);
                }

                place.Shown = [];
                startsWatching = ReferenceEquals(NextSpectator(), place);

                if (startsWatching) {
                    StartWatching(place);
                }
                else {
                    Show(place);
                }
            }

            if (startsWatching) {
                ShowRoom(place);
            }
        }
    }

    /// <summary>Shows the line again to a player who opens the room a second time. False when they no longer stand in it.</summary>
    public bool Return(RoomQueuePlace place)
    {
        lock (place.EntrySync) {
            lock (_sync) {
                if (!_visitors.Waiting.Contains(place)) {
                    return false;
                }

                if (!ReturnToLine(place)) {
                    place.Client.Send(new OpenConnectionComposer(room.Id));
                }

                place.Shown = [];
                Show(place);

                return true;
            }
        }
    }

    public bool Leave(RoomQueuePlace place)
    {
        lock (_sync) {
            StopWatching(place);
            var isLeaving = _visitors.Remove(place);
            UpdateWaiting();

            return isLeaving;
        }
    }

    /// <summary>Takes a player out of the line, who then gets this answer. False when they do not stand in it.</summary>
    public bool TurnAway(int userId, CantConnectComposer answer)
    {
        RoomQueuePlace? place;

        lock (_sync) {
            place = _visitors.Waiting.FirstOrDefault(waiting => waiting.Client.GetHabbo()?.Id == userId);
        }

        if (place == null) {
            return false;
        }

        lock (place.EntrySync) {
            if (!Leave(place)) {
                return false;
            }

            Release(place);
            Refuse(place.Client, answer);

            return true;
        }
    }

    /// <summary>Lets the first players in when there are places, and tells the others where they stand.</summary>
    public void Cycle()
    {
        if (!_hasWaiting) {
            return;
        }

        List<RoomQueuePlace> turns = [];
        List<RoomQueuePlace> spectators = [];

        lock (_sync) {
            foreach (var gone in _visitors.Waiting.Where(place => place.Client.GetHabbo() is null or { HasDisconnected: true }).ToArray()) {
                Leave(gone);
            }

            while (_visitors.Waiting.FirstOrDefault() is { } first && room.UserCount + _entering < room.UsersMax) {
                _visitors.Remove(first);
                _entering++;
                turns.Add(first);
            }

            while (NextSpectator() is { } next) {
                StartWatching(next);
                spectators.Add(next);
            }

            foreach (var place in _visitors.Waiting) {
                Show(place);
            }
        }

        foreach (var place in turns) {
            letIn(() => TakeTurn(place));
        }

        foreach (var place in spectators) {
            letIn(() =>
            {
                lock (place.EntrySync) {
                    if (_spectators.Contains(place.Client)) {
                        ShowRoom(place);
                    }
                }
            });
        }
    }

    /// <summary>Ends the line and returns the players who stood in it. Their clients leave the room.</summary>
    public IReadOnlyList<GameClient> Disband() => Disband(null);

    /// <summary>Ends the line of a room that closes.</summary>
    public void Close() => Disband(new(RoomQueueError.RoomClosed));

    private IReadOnlyList<GameClient> Disband(CantConnectComposer? answer)
    {
        RoomQueuePlace[] places;

        lock (_sync) {
            _isClosed = true;
            places = [.. _visitors.Waiting];

            foreach (var place in places) {
                Leave(place);
            }
        }

        foreach (var place in places) {
            Release(place);
            Refuse(place.Client, answer);
        }

        return [.. places.Select(place => place.Client)];
    }

    private void TakeTurn(RoomQueuePlace place)
    {
        try {
            lock (place.EntrySync) {
                bool wasWatching;

                lock (_sync) {
                    wasWatching = StopWatching(place);
                }

                if (place.Client.GetHabbo() is { } habbo && ReferenceEquals(habbo.QueuePlace, place)) {
                    LetIn(place, habbo, wasWatching);
                }
            }
        }
        catch (Exception error) {
            ExceptionLogger.LogException(error);
        }
        finally {
            lock (_sync) {
                _entering--;
                UpdateWaiting();
            }
        }
    }

    private void LetIn(RoomQueuePlace place, Users.Habbo habbo, bool wasWatching)
    {
        var client = place.Client;

        try {
            // The room can have changed while the player waited.
            switch (habbo.AskAtDoor(room, place.Password, place.IsAdmitted)) {
                case RoomDoorAnswer.Open:
                    break;
                case RoomDoorAnswer.Banned:
                    Refuse(client, new(RoomConnectionError.Banned));

                    return;
                case RoomDoorAnswer.RaidGuard:
                    Refuse(client, new(RoomQueueError.RoomClosed));

                    return;
                default:
                    Refuse(client, new(RoomQueueError.EntryRefused));

                    return;
            }

            if (room.Plugins?.RoomEntering(habbo, room) == false) {
                Refuse(client, null);

                return;
            }

            if (wasWatching) {
                client.Send(new YouAreNotSpectatorComposer(room.Id));
            }

            if (!habbo.EnterRoom(room)) {
                Refuse(client, new(RoomQueueError.RoomClosed));
            }
        }
        finally {
            Release(place);
        }

        // A player who disconnects during the entry is already cleaned up, so nothing else takes the avatar out.
        if (habbo.HasDisconnected) {
            room.GetRoomUserManager()?.RemoveUserFromRoom(client, false);
        }
    }

    private void ShowRoom(RoomQueuePlace place)
    {
        entry.Watch(place.Client, room);

        lock (_sync) {
            if (_visitors.Waiting.Contains(place)) {
                place.Shown = [];
                Show(place);
            }
        }
    }

    private bool ReturnToLine(RoomQueuePlace place)
    {
        var wasWatching = StopWatching(place);

        if (wasWatching) {
            place.Client.Send(new OpenConnectionComposer(room.Id));
        }

        return wasWatching;
    }

    private RoomQueuePlace? NextSpectator() => _watching.Length >= MaxSpectators ? null
        : _spectatorLine.Waiting.FirstOrDefault(place => place.WatchedAt is not { } last || clock.GetUtcNow() - last >= WatchInterval);

    private void StartWatching(RoomQueuePlace place)
    {
        _spectatorLine.Remove(place);
        place.WatchedAt = clock.GetUtcNow();
        SetWatching(_watching.Add(place));
    }

    private bool StopWatching(RoomQueuePlace place)
    {
        place.Target = RoomQueueTarget.Visitors;
        _spectatorLine.Remove(place);

        if (!_watching.Contains(place)) {
            return false;
        }

        SetWatching(_watching.Remove(place));

        return true;
    }

    private void SetWatching(ImmutableArray<RoomQueuePlace> watching)
    {
        _watching = watching;
        _spectators = [.. watching.Select(place => place.Client)];
    }

    private void Show(RoomQueuePlace place)
    {
        var visitors = LineOf(_visitors, RoomQueueTarget.Visitors, place);
        ImmutableArray<RoomQueueLine> lines = [visitors];

        if (MaxSpectators > 0 && !_watching.Contains(place)) {
            var spectators = LineOf(_spectatorLine, RoomQueueTarget.Spectators, place);
            lines = place.Target == RoomQueueTarget.Spectators ? [spectators, visitors] : [visitors, spectators];
        }

        if (!lines.SequenceEqual(place.Shown)) {
            place.Shown = lines;
            place.Client.Send(new RoomQueueStatusComposer(room.Id, lines));
        }
    }

    private static RoomQueueLine LineOf(WaitingLine<RoomQueuePlace> line, RoomQueueTarget target, RoomQueuePlace place)
    {
        var before = line.CountBefore(place, place.IsClubMember);

        return new(target, before, place.IsClubMember ? before : null);
    }

    private void UpdateWaiting() => _hasWaiting = _entering > 0 || _visitors.Count > 0;

    private static void Release(RoomQueuePlace place)
    {
        if (place.Client.GetHabbo() is { } habbo && ReferenceEquals(habbo.QueuePlace, place)) {
            habbo.QueuePlace = null;
        }
    }

    private static void Refuse(GameClient client, CantConnectComposer? answer)
    {
        if (answer != null) {
            client.Send(answer);
        }

        client.Send(new CloseConnectionComposer());
    }

    private int Read(string key, int defaultLimit) => int.TryParse(settings.GetOptionalValue(key), out var limit) && limit >= 0 ? limit : defaultLimit;
}
