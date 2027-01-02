using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Plus.Communication.RCON.Commands;
using Plus.HabboHotel.Users.Grants;

namespace Plus.Communication.RCON;

public sealed class RconConnection : IDisposable
{
    // Fits a grant bundle at its decoded cap (8192 bytes, Base64 10924 characters) with room for the envelope.
    internal const int MaxRequestBytes = 16384;
    private const int MaxLegacyParameterLength = 1024;
    private const string InvalidRequest = "Invalid RCON request.";
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(2);
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly JsonSerializerOptions JsonOptions = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    private static readonly JsonSerializerOptions ReplyOptions = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private static readonly HashSet<string> AcknowledgedCommands = new(StringComparer.Ordinal)
    {
        "alert_user", "disconnect_user", "give_user_badge", "give_user_currency", "grant_user_bundle", "plugins",
        "reload_campaigns", "reload_catalog", "reload_filter", "reload_user_motto", "reload_user_rank", "shutdown", "take_user_badge", "take_user_currency",
        "update_user_settings",
    };

    private readonly ILogger<RconConnection> _logger;
    private readonly ICommandManager _commands;
    private readonly byte[]? _secret;
    private readonly byte[] _buffer = new byte[1024];
    private readonly object _gate = new();
    private readonly MemoryStream _request = new();
    private readonly ITimer _timeout;
    private Socket? _socket;
    private Action? _leavePlace;
    private bool _jsonRequest;
    private RequestState _state;
    private int _disposed;

    /// <param name="leavePlace">Runs once, when the request is read or the connection is over. A command that takes long then holds up no other caller.</param>
    internal RconConnection(Socket socket, ILogger<RconConnection> logger, ICommandManager commands, TimeProvider time, byte[]? secret = null, Action? leavePlace = null)
    {
        _socket = socket;
        _logger = logger;
        _commands = commands;
        _secret = secret;
        _leavePlace = leavePlace;
        _timeout = time.CreateTimer(_ => TimeoutRequest(), null, RequestTimeout, Timeout.InfiniteTimeSpan);
        Receive();
    }

    private void Receive()
    {
        try {
            _socket?.BeginReceive(_buffer, 0, _buffer.Length, SocketFlags.None, OnCallBack, null);
        }
        catch {
            Dispose();
        }
    }

    internal void OnCallBack(IAsyncResult asyncResult)
    {
        try {
            var socket = _socket;

            if (socket == null) {
                return;
            }

            var bytes = socket.EndReceive(asyncResult);

            lock (_gate) {
                if (_state != RequestState.Pending) {
                    return;
                }

                if (bytes == 0) {
                    if (_jsonRequest && _request.Length > 0) {
                        ProcessJsonRequest();
                    }
                    else {
                        Dispose();
                    }

                    return;
                }

                if (_request.Length == 0) {
                    var marker = FirstNonWhitespace(_buffer.AsSpan(0, bytes));

                    if (marker == 0) {
                        _jsonRequest = true;
                        _request.Write(_buffer, 0, bytes);
                        Receive();

                        return;
                    }

                    _jsonRequest = marker == (byte)'{';
                }

                if (!_jsonRequest) {
                    _state = RequestState.Processing;

                    if (_secret != null) {
                        _logger.LogWarning("Refused a legacy RCON request because the legacy format cannot carry Rcon:Secret.");
                        Reject(InvalidRequest);

                        return;
                    }

                    var data = Encoding.Default.GetString(_buffer, 0, bytes);
                    LeavePlace();

                    if (!_commands.Parse(data)) {
                        _logger.LogError("Failed to execute a MUS command. Raw data: {Data}", ForTheLog(data));
                    }

                    Dispose();

                    return;
                }

                if (_request.Length + bytes > MaxRequestBytes) {
                    _state = RequestState.Processing;
                    Reject(GrantOutcome.TooLarge);

                    return;
                }

                _request.Write(_buffer, 0, bytes);

                if (_request.GetBuffer().AsSpan(0, (int)_request.Length).IndexOf((byte)'\n') >= 0) {
                    ProcessJsonRequest();
                }
                else {
                    Receive();
                }
            }
        }
        catch (Exception exception) {
            _logger.LogWarning(exception, "Failed to read an RCON request.");

            lock (_gate) {
                if (_state != RequestState.Pending) {
                    Dispose();

                    return;
                }

                _state = RequestState.Processing;
                Reject("Malformed RCON request.");
            }
        }
    }

    /// <summary>The words after "plugins" can hold the code of a purge, which goes in no log.</summary>
    private static string ForTheLog(string data) => data.TrimStart().StartsWith("plugins", StringComparison.OrdinalIgnoreCase) ? "plugins" : data;

    private void ProcessJsonRequest()
    {
        _state = RequestState.Processing;
        _timeout.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        try {
            var bytes = _request.GetBuffer().AsSpan(0, (int)_request.Length);
            var newline = bytes.IndexOf((byte)'\n');

            if (newline >= 0) {
                if (!OnlyWhitespace(bytes[(newline + 1)..])) {
                    Reject("Only one RCON request is allowed per connection.");

                    return;
                }

                bytes = bytes[..newline];
            }

            var request = JsonSerializer.Deserialize<AcknowledgedRequest>(StrictUtf8.GetString(bytes), JsonOptions);

            if (!Authorized(request?.Secret)) {
                _logger.LogWarning("Refused an RCON request with a missing or wrong secret.");
                Reject(InvalidRequest);

                return;
            }

            var acknowledged = request?.Command == null ? null : _commands.Acknowledged(request.Command);

            if (!Valid(request, acknowledged != null ? MaxRequestBytes : MaxLegacyParameterLength, acknowledged is PluginRconCommand)) {
                Reject(InvalidRequest);

                return;
            }

            LeavePlace();

            if (acknowledged != null) {
                _ = AnswerAsync(acknowledged, request!.Parameters!);

                return;
            }

            var legacy = request!.Command + Convert.ToChar(1) + string.Join(':', request.Parameters!);

            if (!_commands.Parse(legacy)) {
                Reject($"RCON command '{request.Command}' was rejected.");

                return;
            }

            Respond(0, "OK");
        }
        catch (JsonException) {
            Reject("Malformed RCON JSON.");
        }
        catch (DecoderFallbackException) {
            Reject("RCON request is not valid UTF-8.");
        }
        catch (Exception exception) {
            _logger.LogWarning(exception, "Failed to execute an acknowledged RCON request.");
            Reject("RCON command failed.");
        }
    }

    private void LeavePlace() => Interlocked.Exchange(ref _leavePlace, null)?.Invoke();

    /// <summary>Holds no thread while the command waits for something.</summary>
    private async Task AnswerAsync(IAcknowledgedRconCommand command, string[] parameters)
    {
        try {
            var outcome = await ExecuteAsync(command, parameters);
            Respond(outcome.Succeeded ? 0 : 1, outcome.Code, outcome.Result, outcome.Detail);
        }
        catch (Exception exception) {
            _logger.LogWarning(exception, "Failed to answer an acknowledged RCON request.");
        }
    }

    private async Task<GrantOutcome> ExecuteAsync(IAcknowledgedRconCommand command, string[] parameters)
    {
        try {
            return await command.Execute(parameters);
        }
        catch (TimeoutException) {
            return GrantOutcome.Fail(GrantOutcome.Busy);
        }
        catch (Exception exception) {
            _logger.LogError(exception, "Acknowledged RCON command {Command} failed.", command.Key);

            return GrantOutcome.Fail(GrantOutcome.InternalError);
        }
    }

    private bool Authorized(string? secret) =>
        _secret == null || (secret != null && CryptographicOperations.FixedTimeEquals(_secret, Encoding.UTF8.GetBytes(secret)));

    /// <param name="ofPlugin">True for a command that a running plugin offers. Its name is not in the fixed list.</param>
    private static bool Valid(AcknowledgedRequest? request, int maxParameterLength, bool ofPlugin)
    {
        if (request?.Command == null || request.Parameters == null || !ofPlugin && !AcknowledgedCommands.Contains(request.Command)) {
            return false;
        }

        if (request.Parameters.Length > 8) {
            return false;
        }

        return request.Parameters.All(parameter => parameter != null && parameter.Length <= maxParameterLength
            && parameter.IndexOfAny([':', Convert.ToChar(1), '\r', '\n', '\0']) < 0);
    }

    private static byte FirstNonWhitespace(ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes) {
            if (value is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')) {
                return value;
            }
        }

        return 0;
    }

    private static bool OnlyWhitespace(ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes) {
            if (value is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')) {
                return false;
            }
        }

        return true;
    }

    private void Reject(string message) => Respond(1, message);

    private void TimeoutRequest()
    {
        lock (_gate) {
            if (_state != RequestState.Pending) {
                return;
            }

            _state = RequestState.TimedOut;
            Reject("RCON request timed out.");
        }
    }

    private void Respond(int status, string message, object? result = null, string? detail = null)
    {
        try {
            var socket = _socket;

            if (socket == null) {
                return;
            }

            var response = JsonSerializer.SerializeToUtf8Bytes(new { status, message, result, detail }, ReplyOptions);
            var framed = new byte[response.Length + 1];
            response.CopyTo(framed, 0);
            framed[^1] = (byte)'\n';
            var sent = 0;

            while (sent < framed.Length) {
                var written = socket.Send(framed, sent, framed.Length - sent, SocketFlags.None);

                if (written == 0) {
                    break;
                }

                sent += written;
            }
        }
        catch (SocketException) { }
        finally {
            Dispose();
        }
    }

    public void Dispose()
    {
        lock (_gate) {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) {
                return;
            }

            _state = RequestState.Disposed;
            _timeout.Dispose();
            var socket = Interlocked.Exchange(ref _socket, null);

            if (socket != null) {
                try {
                    socket.Shutdown(SocketShutdown.Both);
                }
                catch (SocketException) { }

                socket.Dispose();
            }

            _request.Dispose();
        }

        LeavePlace();
    }

    private sealed class AcknowledgedRequest
    {
        [JsonPropertyName("command")]
        public string? Command { get; init; }
        [JsonPropertyName("parameters")]
        public string[]? Parameters { get; init; }
        [JsonPropertyName("secret")]
        public string? Secret { get; init; }
    }

    private enum RequestState
    {
        Pending, Processing, TimedOut, Disposed
    }
}
