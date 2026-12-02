using Microsoft.Extensions.Logging;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    private const int MostBytesInFlight = 1024 * 1024;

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
                    && connection.Send(new Event((ushort)type, entry.Index, ++entry.Sequence, 0, copy ??= body.ToArray()))) {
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
            if (entry.Pending.Count + entry.Unsaved.Count >= _options.EventBuffer) {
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

            // A ready signal also goes out with the next list of players, so a plugin that does not take events now gets it then.
            if (type == EventItem.ClientReady && !entry.Delivering) {
                return false;
            }

            if (entry is { Delivering: true, Pumping: false, Pending.Count: 0 } or { Delivering: false }) {
                return group.Connection.Send(new Invoke(0, entry.Index, EventItem.KindOf(type), body));
            }

            entry.Pending.Enqueue(new(type, body, 0, 0));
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

        // A plugin with player data confirms events with its saves. Until then an event is kept, to send it again after a crash.
        if (entry.HasPlayerData) {
            entry.Unsaved.Enqueue(item);
        }

        return true;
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

                if (item.Type == EventItem.ListOfPlayers) {
                    await SendPlayersAsync(entry, run);
                }
                else if (EventItem.IsInvoke(item.Type)) {
                    lock (entry.EventGate) {
                        if (entry.DeliveryRun != run) {
                            return;
                        }

                        entry.Group?.Connection.Send(new Invoke(0, entry.Index, EventItem.KindOf(item.Type), item.Body));
                    }
                }
                else {
                    var rows = NeedsRows(entry, item) ? await ReadRowsAsync(entry, [WireCodec.Decode<PlayerSnapshot>(item.Body).Id]) : [];

                    lock (entry.EventGate) {
                        if (entry.DeliveryRun != run) {
                            return;
                        }

                        if (rows.Length > 0 && entry.Group is { } group) {
                            group.Connection.Send(new PlayerData(entry.Index, item.Sequence, rows));
                        }

                        if (!Send(entry, item)) {
                            entry.Pumping = false;

                            return;
                        }
                    }
                }

                lock (entry.EventGate) {
                    if (entry.DeliveryRun != run) {
                        return;
                    }

                    entry.Pending.Dequeue();
                }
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

    /// <summary>
    /// Sends the full list of players to a plugin that became active, because it may have missed changes while it started.
    /// A plugin with player data gets the rows of the listed players first.
    /// </summary>
    private async Task SendPlayersAsync(Entry entry, int run)
    {
        for (var attempt = 0; attempt < 4; attempt++) {
            var missing = new List<int>();
            var sent = false;

            _environment.WithOnlinePlayers((players, idle) =>
            {
                lock (entry.EventGate) {
                    if (entry.DeliveryRun != run || entry.Group is not { } group) {
                        sent = true;

                        return;
                    }

                    if (entry.HasPlayerData && _environment.Storage != null) {
                        missing.AddRange(players.Select(player => player.Id).Where(id => !entry.RowsSent.Contains(id)));
                    }

                    // After three rounds the list goes out anyway. The plugin then lacks the rows of players who logged in during all of them.
                    if (missing.Count == 0 || attempt == 3) {
                        group.Connection.Send(new PlayersOnline((ulong)Interlocked.Read(ref _playerVersion), players.ToArray(), idle.ToArray()));
                        AnnounceReady(entry, group, players);
                        sent = true;
                    }
                }
            });

            if (sent) {
                return;
            }

            var rows = await ReadRowsAsync(entry, missing);

            lock (entry.EventGate) {
                if (entry.DeliveryRun == run && rows.Length > 0) {
                    entry.Group?.Connection.Send(new PlayerData(entry.Index, 0, rows));
                }
            }
        }
    }

    /// <summary>Reads the player data rows of these players for a plugin. A failure leaves the plugin without them, and is logged.</summary>
    private async Task<PlayerDataRow[]> ReadRowsAsync(Entry entry, IReadOnlyList<int> players)
    {
        if (_environment.Storage is not { } storage || players.Count == 0) {
            return [];
        }

        try {
            var rows = await storage.LoadPlayerDataAsync(entry.Manifest.Id, players);

            lock (entry.EventGate) {
                entry.RowsSent.UnionWith(players);
            }

            return rows;
        }
        catch (Exception e) {
            _logger.LogError(e, "The player data of the plugin {Plugin} could not be read", entry.Manifest.Id);

            return [];
        }
    }

    /// <summary>The plugin stored everything up to this event. The emulator no longer keeps those events.</summary>
    private static void Saved(Entry entry, ulong lastEvent)
    {
        lock (entry.EventGate) {
            while (entry.Unsaved.TryPeek(out var item) && item.Sequence <= lastEvent) {
                entry.Unsaved.Dequeue();
            }
        }
    }

    private async Task StopOverloadedAsync(Entry entry)
    {
        try {
            var group = entry.Group;
            Fail(entry, $"It did not keep up: {_options.EventBuffer} events wait for it. Restart it when the cause is found.");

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
            _environment.WithOnlinePlayers((players, idle) => group.Connection?.Send(new PlayersOnline((ulong)Interlocked.Read(ref _playerVersion), players.ToArray(), idle.ToArray())));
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
            if (member.Unsaved.Count > 0 || member.Pending.Any(item => EventItem.IsInvoke(item.Type))) {
                var again = member.Unsaved.Concat(member.Pending).Where(item => !EventItem.IsInvoke(item.Type)).ToList();
                member.Unsaved.Clear();
                member.Pending.Clear();

                foreach (var item in again) {
                    member.Pending.Enqueue(item);
                }
            }

            // A late event about a player who logged out meanwhile still shows who the player was.
            var gone = member.Pending.Where(item => item.Type == PluginEventType.PlayerLoggedOut).Select(item => WireCodec.Decode<PlayerSnapshot>(item.Body)).ToArray();

            if (gone.Length > 0) {
                member.Group?.Connection.Send(new PlayersGone(member.Index, gone));
            }

            member.Pending.Enqueue(new(EventItem.ListOfPlayers, [], 0, 0));
            member.DeliveryRun++;
            member.Delivering = true;
            member.Pumping = false;
            Pump(member);
        }
    }

    /// <summary>The process of the plugin ended. Events wait until the plugin runs again.</summary>
    private static void PauseEvents(Entry entry)
    {
        lock (entry.EventGate) {
            entry.DeliveryRun++;
            entry.Delivering = false;
            entry.Pumping = false;
            entry.RowsSent.Clear();

            // The list of players is sent again at the next start.
            if (entry.Pending.Any(item => item.Type == EventItem.ListOfPlayers)) {
                var kept = entry.Pending.Where(item => item.Type != EventItem.ListOfPlayers).ToList();
                entry.Pending.Clear();

                foreach (var item in kept) {
                    entry.Pending.Enqueue(item);
                }
            }
        }
    }

    /// <summary>A plugin that is off gets no events later for the time it was off.</summary>
    private static void StopEvents(Entry entry)
    {
        lock (entry.EventGate) {
            entry.DeliveryRun++;
            entry.Delivering = false;
            entry.Pumping = false;
            entry.Overloaded = false;
            entry.Pending.Clear();
            entry.Unsaved.Clear();
            entry.RowsSent.Clear();
        }
    }

    /// <summary>Something that waits to be sent to a plugin in order.</summary>
    /// <param name="Type">
    /// An event type, <see cref="ListOfPlayers"/> for the place where the full list of players goes,
    /// or one of the invoke types: a command of a player, a client message or a ready signal of a client part.
    /// </param>
    private readonly record struct EventItem(PluginEventType Type, byte[] Body, ulong Sequence, ulong Version)
    {
        public const PluginEventType ListOfPlayers = 0;
        public const PluginEventType Command = (PluginEventType)ushort.MaxValue;
        public const PluginEventType ClientMessage = (PluginEventType)(ushort.MaxValue - 1);
        public const PluginEventType ClientReady = (PluginEventType)(ushort.MaxValue - 2);

        public static bool IsInvoke(PluginEventType type) => type is Command or ClientMessage or ClientReady;

        public static InvokeKind KindOf(PluginEventType type) => type switch
        {
            ClientMessage => InvokeKind.ClientMessage,
            ClientReady => InvokeKind.ClientReady,
            _ => InvokeKind.Command,
        };
    }
}
