using System.Buffers;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

/// <summary>
/// Named messages between plugins and their client parts. Names that start with <c>volt.</c> belong to the plugin layer itself:
/// the list of server plugins, the ready signal and the error reports of client parts.
/// </summary>
internal sealed partial class PluginManager
{
    private const string PluginList = "volt.plugins";
    private const string ReadySignal = "volt.ready";
    private const string ErrorReport = "volt.error";
    private const int ReadySignalsPerMinute = 10;
    private const int ErrorReportsPerMinute = 10;
    private const int PartsPerReadySignal = 64;
    private const int LongestVersion = 32;
    private const int LongestErrorKind = 32;
    private const int LongestErrorText = 200;
    private const int ErrorsKept = 5;

    /// <summary>How long a photo waits for what plugins draw in it.</summary>
    internal static readonly TimeSpan PhotoWait = TimeSpan.FromMilliseconds(500);

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<int, ClientState> _clientStates = new();
    private readonly Lock _listGate = new();
    private volatile byte[] _pluginList = ListOf([]);

    /// <summary>A player logged in. The client gets the list of server plugins, also when it is empty.</summary>
    public void ClientLoggedIn(int playerId)
    {
        lock (_listGate) {
            var client = new ClientState(_clock);
            _clientStates[playerId] = client;
            SendList(playerId, client);
            SendWiredList(playerId);
        }
    }

    /// <summary>A player logged out. What the emulator knew about the client parts of the player is forgotten.</summary>
    public void ClientLoggedOut(int playerId) => _clientStates.TryRemove(playerId, out _);

    /// <summary>Checks a message from the client of a player and passes it on. A message that fails a check is dropped and counted.</summary>
    public void ClientMessage(int playerId, string name, int request, ReadOnlySpan<byte> body)
    {
        if (!_clientStates.TryGetValue(playerId, out var client)) {
            return;
        }

        switch (name) {
            case ReadySignal:
                if (body.Length <= PluginChannel.LargestFromClient && client.ReadySignals.TryTake(ReadySignalsPerMinute, Minute)) {
                    TakeReadySignal(playerId, client, body);
                }

                return;
            case ErrorReport:
                if (body.Length <= PluginChannel.LargestFromClient && client.ErrorReports.TryTake(ErrorReportsPerMinute, Minute)) {
                    TakeErrorReport(body);
                }

                return;
        }

        // A name of the plugin layer itself never names a plugin: "volt" is a reserved id.
        var dot = name.IndexOf('.');

        if (dot <= 0 || !_entries.TryGetValue(name[..dot], out var entry)) {
            return;
        }

        if (!PluginChannel.IsMessageName(name) || request < 0 || body.Length > PluginChannel.LargestFromClient || entry.State != PluginState.Active
            || !client.Messages.TryTake(_options.ClientMessagesPerSecond, Second) || !IsJsonObject(body)
            || !SendInvoke(entry, EventItem.ClientMessage, WireCodec.Encode(new ClientMessageIn(playerId, name, request, body.ToArray())))) {
            Interlocked.Increment(ref entry.MessagesDropped);

            return;
        }

        Interlocked.Increment(ref entry.MessagesIn);
    }

    /// <summary>
    /// Asks every running plugin that draws in photos, all at once. A photo has negative request numbers, which a client cannot send,
    /// so the answer goes to the photo and not to the player.
    /// </summary>
    public async Task<IReadOnlyList<PluginPhoto>> PhotoAsync(int playerId)
    {
        var answers = await Task.WhenAll(_entries.Values.Where(entry => entry.State == PluginState.Active && entry.Manifest.Photo != null)
            .OrderBy(entry => entry.Manifest.Id, StringComparer.Ordinal).Select(entry => AskForPhotoAsync(entry, playerId)).ToArray());

        return answers.OfType<PluginPhoto>().ToArray();
    }

    private async Task<PluginPhoto?> AskForPhotoAsync(Entry entry, int playerId)
    {
        var number = entry.Photos.BeginAsync(PhotoWait, out var reply);

        if (!SendInvoke(entry, EventItem.ClientMessage, WireCodec.Encode(new ClientMessageIn(playerId, entry.Manifest.Photo!, PhotoRequest(number), "{}"u8.ToArray())))) {
            entry.Photos.Remove(number);

            return null;
        }

        if (await reply is not { } answer) {
            return null;
        }

        using var document = Parse(answer.Body);

        return document?.RootElement is { ValueKind: JsonValueKind.Object } data ? new(entry.Manifest.Id, data.Clone()) : null;
    }

    private static int PhotoRequest(uint number) => (int)(number | 0x8000_0000);

    /// <summary>Runs a call of a plugin that sends a message to a client. A message for a client part that is not ready is dropped and counted, which is not an error.</summary>
    private CallOutcome SendToClient(Entry member, ClientMessageOut message)
    {
        var id = member.Manifest.Id;
        CallOutcome? refused = null;

        if (!PluginChannel.IsMessageOf(id, message.Name)) {
            refused = new(CallStatus.Invalid, $"A message name starts with the plugin id and a dot, such as '{id}.state', and has at most 64 letters, digits, dots, hyphens and underscores after it.");
        }
        else if (message.TooLarge || message.Body.Length > PluginChannel.LargestToClient) {
            refused = new(CallStatus.Invalid, $"A message to a client has at most {PluginChannel.LargestToClient / 1024} KB of JSON.");
        }
        else if (message.Request < 0) {
            // An answer that comes after the wait has no photo any more.
            if (message.Name == member.Manifest.Photo) {
                member.Photos.Complete((uint)message.Request & 0x7FFF_FFFF, new(0, "", message.Body));

                return CallStatus.Ok;
            }

            refused = new(CallStatus.Invalid, "A request number is 0 or more.");
        }

        // An answer goes back without the ready check: the client part asked for it, so it runs.
        if (refused != null || !_clientStates.TryGetValue(message.PlayerId, out var client) || message.Request == 0 && client.ReadyVersion(id) == null
            || !_environment.SendToClient(message.PlayerId, message.Name, message.Request, message.Body)) {
            Interlocked.Increment(ref member.MessagesDropped);

            return refused ?? CallStatus.Ok;
        }

        Interlocked.Increment(ref member.MessagesOut);

        return CallStatus.Ok;
    }

    /// <summary>The client parts of a player that became ready. A part with another <c>messages</c> number than the manifest is ignored and counted.</summary>
    private void TakeReadySignal(int playerId, ClientState client, ReadOnlySpan<byte> body)
    {
        using var document = Parse(body);

        if (document?.RootElement is not { ValueKind: JsonValueKind.Object } root || !root.TryGetProperty("parts", out var parts) || parts.ValueKind != JsonValueKind.Array) {
            return;
        }

        var named = new HashSet<string>(StringComparer.Ordinal);

        foreach (var part in parts.EnumerateArray().Take(PartsPerReadySignal)) {
            if (part.ValueKind != JsonValueKind.Object || Text(part, "id") is not { } id || !named.Add(id) || Text(part, "version") is not { Length: > 0 and <= LongestVersion } version
                || !part.TryGetProperty("messages", out var number) || number.ValueKind != JsonValueKind.Number
                || !part.TryGetProperty("start", out var startNumber) || startNumber.ValueKind != JsonValueKind.Number || !_entries.TryGetValue(id, out var entry)) {
                continue;
            }

            if (!number.TryGetInt32(out var messages) || messages != entry.Manifest.Messages) {
                Interlocked.Increment(ref entry.ReadyRefused);

                continue;
            }

            // The start counter changes under this lock, so a signal of an older start cannot count for the new client part.
            lock (_lock) {
                // A client part becomes ready once for each start. A signal for a part that is ready already tells the plugin nothing new.
                if (!entry.InList || !startNumber.TryGetInt32(out var start) || start != entry.Starts || client.ReadyVersion(id) != null) {
                    continue;
                }

                client.SetReady(id, version);

                // A plugin that does not take it now hears of it with the list of players when it runs again.
                SendInvoke(entry, EventItem.ClientReady, WireCodec.Encode(new ClientReadyLine(playerId, version)));
            }
        }
    }

    /// <summary>An error of a client part, for a plugin that the emulator knows. The owner sees the last ones in <c>plugins info</c>.</summary>
    private void TakeErrorReport(ReadOnlySpan<byte> body)
    {
        using var document = Parse(body);

        if (document?.RootElement is not { ValueKind: JsonValueKind.Object } root || Text(root, "id") is not { } id || Text(root, "kind") is not { Length: > 0 and <= LongestErrorKind } kind
            || Text(root, "text") is not { } text || !_entries.TryGetValue(id, out var entry)) {
            return;
        }

        var line = Printable($"{kind}: {(text.Length > LongestErrorText ? text[..LongestErrorText] : text)}");

        lock (entry.ClientErrors) {
            entry.ClientErrorCount++;
            entry.ClientErrors.Enqueue(line);

            while (entry.ClientErrors.Count > ErrorsKept) {
                entry.ClientErrors.Dequeue();
            }
        }
    }

    /// <summary>
    /// Tells a plugin which online players have its client part ready, after the list of players. Runs under the event gate.
    /// Ready signals that wait behind the list are part of it, so they are not sent a second time.
    /// </summary>
    private void AnnounceReady(Entry entry, Group group, IReadOnlyList<PlayerSnapshot> players)
    {
        var id = entry.Manifest.Id;

        foreach (var player in players) {
            if (_clientStates.TryGetValue(player.Id, out var client) && client.ReadyVersion(id) is { } version) {
                if (group.Connection.Send(new Invoke(0, entry.Index, InvokeKind.ClientReady, WireCodec.Encode(new ClientReadyLine(player.Id, version))))) {
                    entry.InvokesSent++;
                }
            }
        }

        if (entry.Pending.Any(item => item.Type == EventItem.ClientReady)) {
            var kept = entry.Pending.Where(item => item.Type != EventItem.ClientReady).ToList();
            entry.Pending.Clear();

            foreach (var item in kept) {
                entry.Pending.Enqueue(item);
            }

            entry.WaitingInvokes = kept.Count(item => EventItem.IsInvoke(item.Type));
        }
    }

    /// <summary>A plugin that the owner starts again has a new client part, which sends its own ready signal.</summary>
    private void ForgetReady(string pluginId)
    {
        foreach (var client in _clientStates.Values) {
            client.SetReady(pluginId, null);
        }
    }

    private int CountReady(string pluginId) => _clientStates.Values.Count(client => client.ReadyVersion(pluginId) != null);

    /// <summary>Takes the list that game threads read and sends it to the clients that have an older one. Runs under the manager's lock.</summary>
    private void PublishList()
    {
        var list = ListOf(_entries.Values.Where(entry => entry.InList).OrderBy(entry => entry.Manifest.Id, StringComparer.Ordinal));

        if (list.AsSpan().SequenceEqual(_pluginList)) {
            return;
        }

        _pluginList = list;
        _ = Task.Run(SendListToAll);
    }

    private void SendListToAll()
    {
        try {
            lock (_listGate) {
                foreach (var (playerId, client) in _clientStates) {
                    SendList(playerId, client);
                }
            }
        }
        catch (Exception e) {
            // This runs on a thread of the pool, where an error that nobody catches ends the emulator.
            _logger.LogError(e, "The list of plugins could not be sent to the clients");
        }
    }

    /// <summary>Runs under the list gate, so every client gets the lists in the order in which they changed.</summary>
    private void SendList(int playerId, ClientState client)
    {
        var list = _pluginList;

        if (ReferenceEquals(client.List, list)) {
            return;
        }

        client.List = list;
        _environment.SendToClient(playerId, PluginList, 0, list);
    }

    private static byte[] ListOf(IEnumerable<Entry> entries)
    {
        var buffer = new ArrayBufferWriter<byte>();

        using (var json = new Utf8JsonWriter(buffer)) {
            json.WriteStartObject();
            json.WriteStartArray("plugins");

            foreach (var entry in entries) {
                json.WriteStartObject();
                json.WriteString("id", entry.Manifest.Id);
                json.WriteNumber("messages", entry.Manifest.Messages);
                json.WriteNumber("start", entry.Starts);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    private static bool IsJsonObject(ReadOnlySpan<byte> body)
    {
        try {
            var reader = new Utf8JsonReader(body);

            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) {
                return false;
            }

            reader.Skip();

            return !reader.Read();
        }
        catch (JsonException) {
            return false;
        }
    }

    private static JsonDocument? Parse(ReadOnlySpan<byte> body)
    {
        try {
            var reader = new Utf8JsonReader(body);

            return JsonDocument.ParseValue(ref reader);
        }
        catch (JsonException) {
            return null;
        }
    }

    private static string? Text(JsonElement element, string property)
    {
        try {
            return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }
        catch (InvalidOperationException) {
            // The bytes of the text are not valid UTF-8. It is a text that does not fit, like any other.
            return null;
        }
    }

    /// <summary>Client text goes to the console, so control characters become spaces.</summary>
    private static string Printable(string text)
    {
        var printable = new StringBuilder(text.Length);

        foreach (var character in text) {
            printable.Append(char.IsControl(character) ? ' ' : character);
        }

        return printable.ToString();
    }

    /// <summary>What the emulator knows about the client of one player who is online.</summary>
    private sealed class ClientState(TimeProvider clock)
    {
        private readonly Dictionary<string, string> _ready = new(StringComparer.Ordinal);

        /// <summary>The last list of server plugins that this client got. Only the list gate changes it.</summary>
        public byte[]? List;

        public RateLimit Messages { get; } = new(clock);
        public RateLimit ReadySignals { get; } = new(clock);
        public RateLimit ErrorReports { get; } = new(clock);

        /// <summary>The version of the ready client part of this plugin, or null.</summary>
        public string? ReadyVersion(string pluginId)
        {
            lock (_ready) {
                return _ready.GetValueOrDefault(pluginId);
            }
        }

        /// <param name="version">Null when the client part is not ready any more.</param>
        public void SetReady(string pluginId, string? version)
        {
            lock (_ready) {
                if (version == null) {
                    _ready.Remove(pluginId);
                }
                else {
                    _ready[pluginId] = version;
                }
            }
        }
    }

    /// <summary>Lets a set number of things through per stretch of time. Unused ones do not add up beyond that number.</summary>
    private sealed class RateLimit(TimeProvider clock)
    {
        private double _left = -1;
        private long _lastRefill;

        public bool TryTake(int amount, TimeSpan per)
        {
            lock (this) {
                var now = clock.GetTimestamp();
                _left = _left < 0 ? amount : Math.Min(amount, _left + (clock.GetElapsedTime(_lastRefill, now) / per * amount));
                _lastRefill = now;

                if (_left < 1) {
                    return false;
                }

                _left--;

                return true;
            }
        }
    }
}
