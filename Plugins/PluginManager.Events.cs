using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    private const int MostBytesInFlight = 1024 * 1024;
    private const int MostRowBytesPerMessage = 1024 * 1024;
    private const int MostRightsPerMessage = 500;
    private const int FirstReadPauseMs = 250;
    private const int MostWaitingInvokes = 1000;

    /// <summary>A plugin that has more events than this to handle gets no lossy events, such as steps, until it catches up.</summary>
    private const int MostLossyBacklog = 200;
    private const int LongestReadPauseMs = 5000;

    private long _playerVersion;

    /// <summary>True when a running plugin asked for this event. Game code checks it before it builds an event.</summary>
    public bool HasSubscribers(PluginEventType type) => _subscriptions.Events.ContainsKey(type);

    /// <summary>Sends an event to every plugin that asked for it. Returns at once.</summary>
    public void Publish(PluginEventType type, ReadOnlySpan<byte> body)
    {
        var subscribers = _subscriptions.Events.GetValueOrDefault(type);
        var aboutPlayers = type is PluginEventType.PlayerLoggedIn or PluginEventType.PlayerLoggedOut or PluginEventType.PlayerEnteredRoom or PluginEventType.PlayerLeftRoom
            or PluginEventType.PlayerIdleChanged or PluginEventType.PlayerChanged;

        if (subscribers == null && !aboutPlayers) {
            return;
        }

        var copy = body.ToArray();

        // Events about players come one at a time. This number puts them and the full lists of players in one order for every plugin.
        var version = aboutPlayers ? (ulong)Interlocked.Increment(ref _playerVersion) : 0;

        foreach (var entry in subscribers ?? []) {
            Deliver(entry, type, copy, version);
        }

        if (!aboutPlayers) {
            return;
        }

        // Every plugin keeps its own list of players. A plugin that did not ask for this event still learns what it changes.
        foreach (var group in Groups()) {
            group.Connection?.Send(new Event((ushort)type, PluginChannel.NoPlugin, 0, version, copy));
        }
    }

    /// <summary>
    /// Sends a lossy event, such as a step, only to the plugins that take events at this moment. It is never kept:
    /// not for a plugin that restarts, falls behind or waits for the rows of a player. Each event that is not sent is counted.
    /// </summary>
    public void PublishLossy(PluginEventType type, ReadOnlySpan<byte> body)
    {
        if (_subscriptions.Events.GetValueOrDefault(type) is not { } subscribers) {
            return;
        }

        byte[]? copy = null;

        foreach (var entry in subscribers) {
            lock (entry.EventGate) {
                if (entry is { State: PluginState.Active, Delivering: true, Pumping: false, Pending.Count: 0, Group.Connection: { WaitingBytes: <= MostBytesInFlight } connection }
                    && entry.EventsInProcess < Math.Min(MostLossyBacklog, _options.EventBuffer)
                    && connection.Send(new Event((ushort)type, entry.Index, ++entry.Sequence, 0, copy ??= body.ToArray()))) {
                    NoteSent(entry, entry.Sequence);

                    continue;
                }
            }

            Interlocked.Increment(ref entry.EventsDropped);
        }
    }

    /// <summary>Sends an event to one plugin, or keeps it while the plugin restarts or while rows of a player are read for it.</summary>
    private void Deliver(Entry entry, PluginEventType type, byte[] body, ulong version)
    {
        lock (entry.EventGate) {
            // Commands and client messages that wait are not events. They have their own limit and do not stop a plugin.
            // Events that are not saved yet include those that the plugin process has not handled yet.
            if (entry.Pending.Count - entry.WaitingInvokes + Math.Max(entry.Unsaved.Count, entry.EventsInProcess) >= _options.EventBuffer) {
                // A plugin that a stop holds cannot keep up, and that is not its fault.
                if (entry.Paused || entry.Keeping) {
                    if (Interlocked.Increment(ref entry.History.NotKept) == 1) {
                        _logger.LogWarning("{Events} events wait for the plugin {Plugin} while it is stopped. New ones are dropped", _options.EventBuffer, entry.Manifest.Id);
                    }

                    return;
                }

                // At most one more buffer is dropped, so a plugin that never catches up is stopped too.
                if (CatchesUp(entry) && ++entry.DroppedMeanwhile <= _options.EventBuffer) {
                    Interlocked.Increment(ref entry.EventsDropped);

                    if (entry.DroppedMeanwhile == 1) {
                        _logger.LogWarning("The plugin {Plugin} still handles the events from before its start. New ones that do not fit in the buffer are dropped", entry.Manifest.Id);
                    }

                    return;
                }

                if (!entry.Overloaded) {
                    entry.Overloaded = true;
                    _ = Task.Run(() => StopOverloadedAsync(entry));
                }

                return;
            }

            var item = new EventItem(type, body, ++entry.Sequence, version);

            if (entry is { Delivering: true, Pumping: false, Pending.Count: 0 } && !NeedsRows(entry, item) && Send(entry, item)) {
                return;
            }

            entry.Pending.Enqueue(item);
            Pump(entry);
        }
    }

    /// <summary>True while an event from before the start of the plugin waits, runs or is not saved. Runs under the event gate.</summary>
    private static bool CatchesUp(Entry entry) =>
        entry.Unsaved.TryPeek(out var unsaved) && unsaved.Sequence <= entry.CatchesUpTo
        || entry.InProcess.TryPeek(out var inProcess) && inProcess <= entry.CatchesUpTo
        || entry.Pending.Any(item => item.Sequence > 0 && item.Sequence <= entry.CatchesUpTo);

    /// <summary>
    /// Sends a command, a client message or a ready signal to a plugin. It goes after the events that wait for the plugin,
    /// so the plugin has heard of the player, and has the player's rows and rights, when it runs.
    /// </summary>
    /// <param name="type">One of the invoke types of <see cref="EventItem"/>.</param>
    private bool SendInvoke(Entry entry, PluginEventType type, byte[] body)
    {
        lock (entry.EventGate) {
            if (entry is not { State: PluginState.Active, Group: { } group }) {
                return false;
            }

            // A plugin that takes no events at this moment starts or stops. A command would run before the events that wait for it.
            // A ready signal also goes out with the next list of players.
            // A pause can be undone. The signal then waits for that.
            if (!entry.Delivering && !(entry.Paused && type == EventItem.ClientReady)) {
                return false;
            }

            // The line of a plugin can stand still, for example while rows of a player cannot be read, and a slow plugin can fall behind.
            // What players send must not grow either without end.
            // A ready signal comes once for each login and start, and the client does not send it again, so it always waits.
            if (type != EventItem.ClientReady && entry.WaitingInvokes + entry.InvokesInProcess >= Math.Min(MostWaitingInvokes, _options.EventBuffer)) {
                return false;
            }

            if (entry is { Delivering: true, Pumping: false, Pending.Count: 0 }) {
                if (!group.Connection.Send(new Invoke(0, entry.Index, EventItem.KindOf(type), body))) {
                    return false;
                }

                entry.InvokesSent++;

                return true;
            }

            entry.Pending.Enqueue(new(type, body, 0, 0));
            entry.WaitingInvokes++;
            Pump(entry);

            return true;
        }
    }

    /// <summary>A login is sent after the rows of that player, so the plugin has them when it hears of the player.</summary>
    private bool NeedsRows(Entry entry, EventItem item) => entry.HasPlayerData && item.Type == PluginEventType.PlayerLoggedIn && _environment.Storage != null;

    /// <summary>Runs under the event gate of the entry.</summary>
    private bool Send(Entry entry, EventItem item)
    {
        if (entry is not { State: PluginState.Active, Group: { } group }) {
            return false;
        }

        // The rights of a player go before the login, so the plugin has them when it hears of the player.
        if (item.Type == PluginEventType.PlayerLoggedIn && entry.Keys.Length > 0) {
            group.Connection.Send(new PlayerRights(entry.Index, [_environment.RightsOf(WireCodec.Decode<PlayerSnapshot>(item.Body).Id, entry.Keys, entry.NumberKeys)]));
        }

        // A closed connection sends nothing. The event then waits for the next process.
        if (!group.Connection.Send(new Event((ushort)item.Type, entry.Index, item.Sequence, item.Version, item.Body))) {
            return false;
        }

        NoteSent(entry, item.Sequence);

        // A plugin with player data confirms events with its saves. Until then an event is kept, to send it again after a crash.
        if (entry.HasPlayerData && item.Type != EventItem.CheckMark) {
            entry.Unsaved.Enqueue(item);
        }

        return true;
    }

    /// <summary>
    /// Puts a check mark in the line of each marketplace plugin. No plugin code runs for it, so a plugin that finishes it shows that its line moves.
    /// The next one comes only after that.
    /// </summary>
    private void SendCheckMarks()
    {
        foreach (var entry in _entries.Values.Where(entry => entry.Managed)) {
            lock (entry.EventGate) {
                if (entry is not { State: PluginState.Active, Delivering: true } || entry.CheckMark > entry.DoneEvent) {
                    continue;
                }

                entry.CheckMark = ++entry.Sequence;
                entry.Pending.Enqueue(new(EventItem.CheckMark, [], entry.CheckMark, 0));
                Pump(entry);
            }
        }
    }

    /// <summary>Starts the work that sends the waiting events in order. Runs under the event gate of the entry.</summary>
    private void Pump(Entry entry)
    {
        if (!entry.Delivering || entry.Pumping || entry.Pending.Count == 0) {
            return;
        }

        entry.Pumping = true;
        var run = entry.DeliveryRun;
        _ = Task.Run(() => PumpAsync(entry, run));
    }

    private async Task PumpAsync(Entry entry, int run)
    {
        var pause = FirstReadPauseMs;

        try {
            while (true) {
                EventItem item;

                lock (entry.EventGate) {
                    if (entry.DeliveryRun != run) {
                        return;
                    }

                    if (entry.Pending.Count == 0) {
                        entry.Pumping = false;

                        return;
                    }

                    item = entry.Pending.Peek();
                }

                // Many waiting events are sent no faster than the plugin process reads them, so the send queue never fills up.
                for (var waited = 0; waited < 2500 && entry.Group?.Connection is { WaitingBytes: > MostBytesInFlight }; waited++) {
                    await Task.Delay(2);
                }

                var step = item.Type switch
                {
                    EventItem.ListOfPlayers => await SendPlayersAsync(entry, run),
                    EventItem.RowsOfGone => await SendRowsAsync(entry, run, item, MemoryMarshal.Cast<byte, int>(item.Body).ToArray(), andEvent: false),
                    _ when NeedsRows(entry, item) => await SendRowsAsync(entry, run, item, [WireCodec.Decode<PlayerSnapshot>(item.Body).Id], andEvent: true),
                    _ => SendNext(entry, run, item),
                };

                if (step == Step.Stop) {
                    return;
                }

                if (step == Step.Done) {
                    pause = FirstReadPauseMs;

                    continue;
                }

                // The rows of a player could not be read. What needs them stays first in line, and the events behind it wait.
                await Task.Delay(pause);
                pause = Math.Min(pause * 2, LongestReadPauseMs);
            }
        }
        catch (Exception e) {
            // This runs on a thread of the pool, where an error that nobody catches ends the emulator.
            _logger.LogError(e, "The events for the plugin {Plugin} could not be sent", entry.Manifest.Id);

            lock (entry.EventGate) {
                if (entry.DeliveryRun == run) {
                    entry.Pumping = false;
                }
            }
        }
    }

    /// <summary>Sends the first waiting item and takes it out of the line in one step, so a restart in between cannot send it twice.</summary>
    private Step SendNext(Entry entry, int run, EventItem item)
    {
        lock (entry.EventGate) {
            if (entry.DeliveryRun != run) {
                return Step.Stop;
            }

            if (EventItem.IsInvoke(item.Type)) {
                if (entry.Group?.Connection.Send(new Invoke(0, entry.Index, EventItem.KindOf(item.Type), item.Body)) == true && !EventItem.IsValue(item.Type)) {
                    entry.InvokesSent++;
                }

                entry.WaitingInvokes--;
            }
            else if (!Send(entry, item)) {
                entry.Pumping = false;

                return Step.Stop;
            }

            entry.Pending.Dequeue();

            return Step.Done;
        }
    }

    /// <summary>
    /// Reads the rows of players and sends them, and after them the login event that waits for them.
    /// A save of the plugin cannot be stored between the read and the send, so the rows are never older than what the plugin holds.
    /// </summary>
    private async Task<Step> SendRowsAsync(Entry entry, int run, EventItem item, int[] players, bool andEvent)
    {
        await entry.DataGate.WaitAsync();

        try {
            lock (entry.EventGate) {
                // The rows of a player who is online went to the plugin when it declared its tables.
                if (!andEvent) {
                    players = players.Where(id => !entry.RowsSent.Contains(id)).ToArray();
                }
            }

            if (await ReadRowsAsync(entry, players) is not { } rows) {
                return Step.Again;
            }

            lock (entry.EventGate) {
                if (entry.DeliveryRun != run) {
                    return Step.Stop;
                }

                if (entry.Group is { } group) {
                    SendRows(entry, group.Connection, item.Sequence, rows);
                }

                if (andEvent && !Send(entry, item)) {
                    entry.Pumping = false;

                    return Step.Stop;
                }

                entry.Pending.Dequeue();

                return Step.Done;
            }
        }
        finally {
            entry.DataGate.Release();
        }
    }

    /// <summary>
    /// Sends the full list of players to a plugin that became active, because it may have missed changes while it started.
    /// A plugin with player data gets the rows of the listed players first. The rights of the listed players go after the list.
    /// </summary>
    private async Task<Step> SendPlayersAsync(Entry entry, int run)
    {
        for (var attempt = 0; ; attempt++) {
            var missing = new List<int>();
            var step = Step.Again;

            _environment.WithOnlinePlayers((players, idle) =>
            {
                lock (entry.EventGate) {
                    if (entry.DeliveryRun != run || entry.Group is not { } group) {
                        step = Step.Stop;

                        return;
                    }

                    if (entry.HasPlayerData && _environment.Storage != null) {
                        missing.AddRange(players.Select(player => player.Id).Where(id => !entry.RowsSent.Contains(id)));
                    }

                    // After three rounds the list goes out anyway. A player who logged in during all of them brings the rows with the login event, which waits behind the list.
                    if (missing.Count == 0 || attempt >= 3) {
                        group.Connection.Send(new PlayersOnline(entry.Index, (ulong)Interlocked.Read(ref _playerVersion), players.ToArray(), idle.ToArray()));
                        SendRights(group.Connection, entry, players);
                        AnnounceReady(entry, group, players);
                        entry.Pending.Dequeue();
                        step = Step.Done;
                    }
                }
            });

            if (step != Step.Again) {
                return step;
            }

            await entry.DataGate.WaitAsync();

            try {
                if (await ReadRowsAsync(entry, missing) is not { } rows) {
                    return Step.Again;
                }

                lock (entry.EventGate) {
                    if (entry.DeliveryRun != run) {
                        return Step.Stop;
                    }

                    if (entry.Group is { } group) {
                        SendRows(entry, group.Connection, 0, rows);
                    }
                }
            }
            finally {
                entry.DataGate.Release();
            }
        }
    }

    /// <summary>Reads the player data rows of these players for a plugin. Null means that the read failed. The failure is logged.</summary>
    private async Task<PlayerDataRow[]?> ReadRowsAsync(Entry entry, IReadOnlyList<int> players)
    {
        if (_environment.Storage is not { } storage || players.Count == 0) {
            return [];
        }

        try {
            return await storage.LoadPlayerDataAsync(entry.Manifest.Id, players);
        }
        catch (Exception e) {
            _logger.LogError(e, "The player data of the plugin {Plugin} could not be read", entry.Manifest.Id);

            return null;
        }
    }

    /// <summary>
    /// Sends rows of players in messages that the plugin process can read, also when the rows are many or large.
    /// The players count as "this process has their rows" only here, where the rows go out. Runs under the event gate of the entry.
    /// </summary>
    private static void SendRows(Entry entry, FrameConnection connection, ulong sequence, PlayerDataRow[] rows)
    {
        foreach (var part in RowParts.Split(rows, MostRowBytesPerMessage)) {
            connection.Send(new PlayerData(entry.Index, sequence, part));
        }

        entry.RowsSent.UnionWith(rows.Select(row => row.PlayerId));
    }

    /// <summary>
    /// Sends the rights of these players to a plugin that reads permission keys. Runs under the event gate of the entry.
    /// Rights go after a list of players, because the plugin process forgets the rights of players that an earlier list does not name.
    /// </summary>
    private void SendRights(FrameConnection connection, Entry entry, IReadOnlyList<PlayerSnapshot> players)
    {
        if (entry.Keys.Length == 0) {
            return;
        }

        foreach (var part in players.Chunk(MostRightsPerMessage)) {
            connection.Send(new PlayerRights(entry.Index, part.Select(player => _environment.RightsOf(player.Id, entry.Keys, entry.NumberKeys)).ToArray()));
        }
    }

    /// <summary>The plugin stored everything up to the last event of the save. The emulator no longer keeps those events.</summary>
    private static void Saved(Entry entry, PlayerDataSave save, RefusedRow[] refused)
    {
        lock (entry.EventGate) {
            if (save.Whole) {
                (entry.WholeSaved, entry.RefusedCount) = (refused.Length == 0, refused.Length);
                entry.Refused = refused.Take(MostRefusedShown).Select(row => row with { Reason = Cut(row.Reason) }).ToArray();
            }

            if (refused.Length == 0) {
                entry.History.NoteSaved(Math.Max(entry.History.SavedEvent, save.LastEvent));
            }
            else if (save.Whole) {
                return;
            }

            while (entry.Unsaved.TryPeek(out var item) && item.Sequence <= save.LastEvent) {
                entry.Unsaved.Dequeue();
            }
        }
    }

    private async Task StopOverloadedAsync(Entry entry)
    {
        try {
            var group = entry.Group;
            Fail(entry, new(ReasonCode.FellBehind, $"It did not keep up: {_options.EventBuffer} events wait for it. Restart it when the cause is found."));

            if (group != null) {
                await group.StopPluginAsync(entry, TimeSpan.FromSeconds(_options.StopSeconds));
            }
        }
        catch (Exception e) {
            _logger.LogError(e, "The overloaded plugin {Plugin} could not be stopped", entry.Manifest.Id);
        }
    }

    private void SendOnlinePlayers(Group group)
    {
        try {
            _environment.WithOnlinePlayers((players, idle) => group.Connection?.Send(new PlayersOnline(PluginChannel.NoPlugin, (ulong)Interlocked.Read(ref _playerVersion), players.ToArray(), idle.ToArray())));
        }
        catch (Exception e) {
            _logger.LogError(e, "The list of online players could not be read for a plugin process");
        }
    }

    /// <summary>
    /// What happened while the plugin was down goes first, then the list of players again, then new events in order.
    /// Events that the plugin got but did not save before its process ended go first of all.
    /// </summary>
    private void StartEvents(Entry member)
    {
        lock (member.EventGate) {
            if (member.Delivering) {
                return;
            }

            // A command or client message that waited when the process ended is not run later: the player has moved on.
            // Ready signals go out again with the list of players.
            var again = member.Unsaved.Concat(member.Pending).Where(item => !EventItem.IsInvoke(item.Type) && !EventItem.IsStep(item.Type)).ToList();
            member.Unsaved.Clear();
            member.Pending.Clear();
            member.WaitingInvokes = 0;
            ForgetHandled(member);

            // A late event about a player who logged out meanwhile still shows who the player was.
            var gone = again.Where(item => item.Type == PluginEventType.PlayerLoggedOut).Select(item => WireCodec.Decode<PlayerSnapshot>(item.Body)).ToArray();

            if (gone.Length > 0) {
                member.Group?.Connection.Send(new PlayersGone(member.Index, gone));

                // The plugin also needs the rows of these players, to handle the events about them and to save the result.
                if (member.HasPlayerData && _environment.Storage != null) {
                    member.Pending.Enqueue(new(EventItem.RowsOfGone, MemoryMarshal.AsBytes<int>(gone.Select(player => player.Id).Distinct().ToArray()).ToArray(), 0, 0));
                }
            }

            foreach (var item in again) {
                member.Pending.Enqueue(item);
            }

            member.Pending.Enqueue(new(EventItem.ListOfPlayers, [], 0, 0));
            member.DeliveryRun++;
            member.Delivering = true;
            member.Pumping = false;
            member.Keeping = false;
            member.LeavesEvents = false;
            member.CatchesUpTo = again.Count > 0 ? again[^1].Sequence : 0;
            member.DroppedMeanwhile = 0;
            Pump(member);
        }
    }

    /// <summary>Holds the events of a plugin that runs. What waits stays in line, so the plugin can go on as if nothing happened.</summary>
    private static void HoldEvents(Entry entry)
    {
        lock (entry.EventGate) {
            entry.DeliveryRun++;
            entry.Delivering = false;
            entry.Pumping = false;
            entry.Paused = true;
        }
    }

    private void ResumeEvents(Entry entry)
    {
        lock (entry.EventGate) {
            entry.Paused = false;
            entry.Delivering = true;
            Pump(entry);
        }
    }

    /// <summary>A new process of the plugin counts what it handled from zero. Runs under the event gate.</summary>
    private static void ForgetHandled(Entry entry)
    {
        NoteDone(entry);
        entry.InProcess.Clear();
        entry.CheckMark = 0;
        entry.EventsSent = 0;
        entry.InvokesSent = 0;
        Interlocked.Exchange(ref entry.EventsHandled, 0);
        Interlocked.Exchange(ref entry.InvokesHandled, 0);
    }

    /// <summary>Runs under the event gate.</summary>
    private static void NoteSent(Entry entry, ulong sequence)
    {
        entry.EventsSent++;
        entry.SentEvent = sequence;
        entry.InProcess.Enqueue(sequence);
    }

    /// <summary>A plugin finishes its events in the order in which it got them. Runs under the event gate.</summary>
    private static void NoteDone(Entry entry)
    {
        while (entry.InProcess.Count > Math.Max(0, entry.EventsInProcess)) {
            entry.DoneEvent = Math.Max(entry.DoneEvent, entry.InProcess.Dequeue());
        }
    }

    /// <summary>The process of the plugin ended. Events wait until the plugin runs again.</summary>
    private static void PauseEvents(Entry entry)
    {
        lock (entry.EventGate) {
            entry.DeliveryRun++;
            entry.Delivering = false;
            entry.Pumping = false;
            entry.Paused = false;
            entry.RowsSent.Clear();

            // The list of players, and the rows of players who left, are sent again at the next start.
            if (entry.Pending.Any(item => EventItem.IsStep(item.Type))) {
                var kept = entry.Pending.Where(item => !EventItem.IsStep(item.Type)).ToList();
                entry.Pending.Clear();

                foreach (var item in kept) {
                    entry.Pending.Enqueue(item);
                }
            }
        }
    }

    /// <summary>
    /// A plugin that is off gets no events later for the time it was off. Only a stop, and a marketplace version that keeps failing,
    /// leave their events for the version that runs next. Runs under the lock of the manager.
    /// </summary>
    private static void StopEvents(Entry entry)
    {
        if (entry.History.KeepsEvents || entry.LeavesEvents) {
            PauseEvents(entry);

            lock (entry.EventGate) {
                entry.Keeping = true;
                entry.Overloaded = false;
                ForgetHandled(entry);
            }

            return;
        }

        lock (entry.EventGate) {
            entry.DeliveryRun++;
            entry.Delivering = false;
            entry.Pumping = false;
            entry.Paused = false;
            entry.Keeping = false;
            entry.Overloaded = false;
            entry.RowsSent.Clear();
            DropEvents(entry);
            ForgetHandled(entry);
        }
    }

    /// <summary>Drops what waits for a plugin and what it did not save.</summary>
    private static void DropEvents(Entry entry)
    {
        lock (entry.EventGate) {
            entry.Pending.Clear();
            entry.WaitingInvokes = 0;
            entry.Unsaved.Clear();
        }
    }

    /// <summary>Drops the events that a stop kept, when no stop keeps them any more and the plugin did not run. Runs under the lock of the manager.</summary>
    private void DropKeptEvents(History history, Entry? entry)
    {
        if (history.KeepsEvents) {
            return;
        }

        history.Shelved = null;

        if (entry is { Keeping: true, LeavesEvents: false } && !IsOn(entry.State)) {
            StopEvents(entry);
        }

        Rebuild();
    }

    /// <summary>Something that waits to be sent to a plugin in order.</summary>
    /// <param name="Type">
    /// An event type, <see cref="ListOfPlayers"/> for the place where the full list of players goes,
    /// <see cref="RowsOfGone"/> for the rows of players who logged out while the plugin was down (their ids are the body), <see cref="CheckMark"/>,
    /// or one of the invoke types: a command of a player, a client message, a ready signal of a client part, or a changed setting or text.
    /// </param>
    /// <summary>What happened to the first waiting item: it was sent, it must be tried again, or this run of the sending is over.</summary>
    private enum Step
    {
        Done,
        Again,
        Stop,
    }

    private readonly record struct EventItem(PluginEventType Type, byte[] Body, ulong Sequence, ulong Version)
    {
        public const PluginEventType ListOfPlayers = 0;
        public const PluginEventType Command = (PluginEventType)ushort.MaxValue;
        public const PluginEventType ClientMessage = (PluginEventType)(ushort.MaxValue - 1);
        public const PluginEventType ClientReady = (PluginEventType)(ushort.MaxValue - 2);
        public const PluginEventType RowsOfGone = (PluginEventType)(ushort.MaxValue - 3);

        /// <summary>An event that no plugin can ask for. The plugin process only puts it in the line and counts it.</summary>
        public const PluginEventType CheckMark = (PluginEventType)(ushort.MaxValue - 4);
        public const PluginEventType SettingChanged = (PluginEventType)(ushort.MaxValue - 5);
        public const PluginEventType TextChanged = (PluginEventType)(ushort.MaxValue - 6);

        /// <summary>True for what is made new for each process, so it is not kept across a process end.</summary>
        public static bool IsStep(PluginEventType type) => type is ListOfPlayers or RowsOfGone or CheckMark;

        public static bool IsInvoke(PluginEventType type) => type is Command or ClientMessage or ClientReady || IsValue(type);

        /// <summary>True for a changed setting or text. The plugin process does not count it as handled.</summary>
        public static bool IsValue(PluginEventType type) => type is SettingChanged or TextChanged;

        public static InvokeKind KindOf(PluginEventType type) => type switch
        {
            ClientMessage => InvokeKind.ClientMessage,
            ClientReady => InvokeKind.ClientReady,
            SettingChanged => InvokeKind.SettingChanged,
            TextChanged => InvokeKind.TextChanged,
            _ => InvokeKind.Command,
        };
    }
}
