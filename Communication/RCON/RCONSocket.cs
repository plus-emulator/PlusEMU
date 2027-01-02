using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;
using Plus.Communication.RCON.Commands;

namespace Plus.Communication.RCON;

public class RconSocket : IRconSocket
{
    internal const int MinimumSecretLength = 32;

    /// <summary>How many callers have a place at the same time. The next ones wait in line.</summary>
    internal const int Places = 64;

    /// <summary>How many callers can wait in line. The system refuses or drops the next ones.</summary>
    private const int MostWaitingConnections = 128;

    private const int SendMilliseconds = 2000;
    private static readonly TimeSpan PauseAfterFault = TimeSpan.FromMilliseconds(100);

    private readonly SemaphoreSlim _places = new(Places);
    private readonly CancellationTokenSource _closing = new();
    private Socket? _listener;
    private IReadOnlyList<string> _allowedConnections = [];
    private byte[]? _secret;
    private readonly ICommandManager _commands;
    private readonly ILogger<RconSocket> _logger;
    private readonly ILogger<RconConnection> _connectionLogger;

    public RconSocket(ICommandManager commandManager, ILogger<RconSocket> logger, ILogger<RconConnection> connectionLogger)
    {
        _commands = commandManager;
        _logger = logger;
        _connectionLogger = connectionLogger;
    }

    /// <summary>Where the socket listens, or null before <see cref="Init"/>.</summary>
    internal EndPoint? EndPoint { get; private set; }

    /// <summary>The places that nobody has. The socket itself has one while it waits for the next caller.</summary>
    internal int FreePlaces => _places.CurrentCount;

    /// <summary>Ends when the socket takes no callers any more.</summary>
    internal Task Accepting { get; private set; } = Task.CompletedTask;

    public void Init(RconConfiguration configuration)
    {
        _secret = ReadSecret(configuration, _logger);
        // Swap in a complete list so the accept loop never sees a partly filled one.
        _allowedConnections = configuration.AllowedAddresses.ToList();

        try {
            var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Parse(configuration.Hostname), configuration.Port));
            listener.Listen(MostWaitingConnections);
            EndPoint = listener.LocalEndPoint;
            _listener = listener;
            Accepting = AcceptAsync(listener);
        }
        catch (Exception e) {
            throw new ArgumentException($"Could not set up Rcon socket:\n{e}");
        }
    }

    public void Close()
    {
        _closing.Cancel();
        _listener?.Dispose();
    }

    private async Task AcceptAsync(Socket listener)
    {
        while (true) {
            try {
                await _places.WaitAsync(_closing.Token);
            }
            catch (OperationCanceledException) {
                return;
            }

            try {
                var socket = await listener.AcceptAsync(_closing.Token);

                // The first bytes can be here already, and a command may not hold up the next caller.
                _ = Task.Run(() => Open(socket));
            }
            catch (Exception) when (_closing.IsCancellationRequested) {
                return;
            }
            catch (Exception exception) {
                _places.Release();
                _logger.LogWarning(exception, "RCON could not take a connection.");
                await Task.Delay(PauseAfterFault);
            }
        }
    }

    private void Open(Socket socket)
    {
        try {
            if (socket.RemoteEndPoint is IPEndPoint { Address: var address } && _allowedConnections.Contains(address.ToString())) {
                socket.SendTimeout = SendMilliseconds;
                _ = new RconConnection(socket, _connectionLogger, _commands, TimeProvider.System, _secret, leavePlace: () => _places.Release());

                return;
            }
        }
        catch (SocketException) { }

        socket.Dispose();
        _places.Release();
    }

    internal static byte[]? ReadSecret(RconConfiguration configuration, ILogger logger)
    {
        if (string.IsNullOrEmpty(configuration.Secret)) {
            if (!IPAddress.TryParse(configuration.Hostname, out var address) || !IPAddress.IsLoopback(address)) {
                logger.LogWarning("RCON listens on {Hostname} without Rcon:Secret, so any process that reaches the port from an allowed address can run commands. " +
                                  "Set Rcon:Secret to a random value of at least {Length} characters.", configuration.Hostname, MinimumSecretLength);
            }

            return null;
        }

        if (configuration.Secret.Length < MinimumSecretLength) {
            throw new InvalidOperationException($"Rcon:Secret must be at least {MinimumSecretLength} characters long. Leave it empty to turn the secret off.");
        }

        return Encoding.UTF8.GetBytes(configuration.Secret);
    }
}
