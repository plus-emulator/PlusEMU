using System.Buffers;
using System.Net;
using System.Net.WebSockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Plus.Communication.Abstractions;
using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.Communication.Revisions;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Nitro;

internal sealed class KestrelNitroServer(IOptions<NitroServerConfiguration> options, FlashPacketFactory factory,
    IRevisionsCache revisions, IPacketManager packets, ILoggerFactory loggers, TimeProvider clock) : INitroServer, IDisposable
{
    internal const int EmptyFragmentLimit = 64;

    private readonly NitroServerConfiguration _config = options.Value;
    private readonly ConnectionAdmission _admission = new(options.Value, clock, loggers.CreateLogger<KestrelNitroServer>());
    private readonly ILogger<GameClient> _logger = loggers.CreateLogger<GameClient>();
    private readonly GameSendBudget _budget = new();
    private readonly NitroReceiveBuffers _receiveBuffers = new();
    private readonly Lock _lifecycle = new();
    private WebApplication? _app;

    internal int EnlargedReceiveBytes => _receiveBuffers.InUse;

    internal int Port => _app is { } app ? new Uri(app.Urls.Single()).Port : 0;

    public Task PacketReceived(GameClient client, uint messageId, IIncomingPacket packet) =>
        packets.TryExecutePacket(client, messageId, packet);

    public bool Start()
    {
        lock (_lifecycle) {
            if (_app != null) {
                return false;
            }

            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { Args = [], EnvironmentName = Environments.Production });
            builder.WebHost.UseKestrelCore();
            builder.Services.AddOptions<KestrelServerOptions>().Configure<IHostApplicationLifetime>(ConfigureKestrel);
            builder.Services.AddRoutingCore();
            builder.Services.AddSingleton<IHostLifetime, EmulatorOwnedLifetime>();
            var app = builder.Build();

            try {
                app.UseWebSockets();
                app.Run(Upgrade);
                app.StartAsync().GetAwaiter().GetResult();
                _app = app;

                return true;
            }
            catch {
                app.DisposeAsync().AsTask().GetAwaiter().GetResult();
                throw;
            }
        }
    }

    public bool Stop()
    {
        lock (_lifecycle) {
            if (_app == null) {
                return false;
            }

            var app = _app;
            _app = null;

            try {
                app.StopAsync().GetAwaiter().GetResult();
            }
            finally {
                app.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }

            return true;
        }
    }

    public void Dispose() => Stop();

    private void ConfigureKestrel(KestrelServerOptions server, IHostApplicationLifetime lifetime)
    {
        server.AddServerHeader = false;
        server.Limits.MaxRequestBodySize = 0;
        server.Limits.MaxConcurrentConnections = _config.MaxConnections;
        server.Limits.MaxConcurrentUpgradedConnections = _config.MaxConnections;
        var address = _config.Hostname.Equals("localhost", StringComparison.OrdinalIgnoreCase) ? IPAddress.Loopback : IPAddress.Parse(_config.Hostname);

        server.Listen(address, _config.Port, endpoint =>
        {
            endpoint.Protocols = HttpProtocols.Http1;
            endpoint.Use(next => connection => Connect(connection, next, lifetime.ApplicationStopping));
        });
    }

    // Direct peers take a slot and all login deadlines start before the HTTP upgrade.
    private async Task Connect(ConnectionContext connection, ConnectionDelegate next, CancellationToken stopping)
    {
        if (connection.RemoteEndPoint is not IPEndPoint peer) {
            return;
        }

        var address = _admission.Resolve(peer.Address, []);
        using var slot = _admission.TryAdmit(address);

        if (slot == null) {
            return;
        }

        var client = new FlashGameClient(this, factory, _logger)
        {
            Id = Guid.NewGuid(),
            Revision = revisions.InternalRevision,
            Clock = clock,
            RemoteAddress = address,
            DisconnectRequested = () => connection.Abort()
        };
        connection.Features.Set(client);
        client.StartLoginDeadline(clock);
        using var shutdown = stopping.Register(connection.Abort);

        try {
            await next(connection);
        }
        finally {
            client.DisconnectRequested = null;
            client.OnTransportDisconnected();
        }
    }

    internal async Task Upgrade(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest) {
            context.Response.Headers.Connection = "close";
            context.Response.StatusCode = StatusCodes.Status400BadRequest;

            return;
        }

        var headers = context.Request.Headers;

        if (_config.AllowedOrigins.Length > 0 && (headers.Origin.Count != 1 ||
            !_config.AllowedOrigins.Contains(headers.Origin[0], StringComparer.OrdinalIgnoreCase))) {
            context.Response.Headers.Connection = "close";
            context.Response.StatusCode = StatusCodes.Status403Forbidden;

            return;
        }

        var client = context.Features.Get<FlashGameClient>()!;
        var peer = client.RemoteAddress!.Value;
        var visitor = _admission.Resolve(peer.Address, headers.SelectMany(header => header.Value.Select(value => (header.Key, value ?? ""))));
        using var slot = peer.IsVisitor ? null : _admission.TryAdmit(visitor);

        if (!peer.IsVisitor && slot == null) {
            context.Response.Headers.Connection = "close";
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;

            return;
        }

        client.RemoteAddress = visitor;
        using var socket = await context.WebSockets.AcceptWebSocketAsync();

        try {
            var status = await RunSession(socket, client, context.RequestAborted);

            if (status.HasValue && !client.Closed.IsCancellationRequested) {
                using var closing = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
                closing.CancelAfter(GameSendQueue.SendTimeout);
                await CloseOutput(socket, status.Value, closing.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException error) {
            _logger.LogDebug(error, "WebSocket closed for connection {ConnectionId}", client.Id);
        }
    }

    private async Task<WebSocketCloseStatus?> RunSession(WebSocket socket, GameClient client, CancellationToken cancellation)
    {
        await using var queue = new GameSendQueue(
            (data, token) => socket.State == WebSocketState.CloseReceived
                ? ValueTask.CompletedTask
                : socket.SendAsync(data, WebSocketMessageType.Binary, true, token),
            client.Disconnect, _budget, clock, _logger);
        var draining = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.DrainRequested = () => draining.TrySetResult();
        client.SendOwned = data =>
        {
            if (!client.Closed.IsCancellationRequested) {
                queue.TrySendOwned(data);
            }
        };

        try {
            var receive = ReceiveMessages(socket, client, draining.Task, cancellation);
            await Task.WhenAny(receive, draining.Task);

            if (!draining.Task.IsCompleted && socket.State != WebSocketState.CloseReceived) {
                return await receive;
            }

            // Cancelling an active write would abort the socket before it could reply to Close.
            using var deadline = new CancellationTokenSource(GameClient.DrainTimeout, clock);
            using var abort = deadline.Token.Register(socket.Abort);

            try {
                await queue.FinishAsync().WaitAsync(deadline.Token);
                await CloseOutput(socket, socket.CloseStatus ?? WebSocketCloseStatus.NormalClosure, deadline.Token);
            }
            finally {
                await receive;
            }

            return null;
        }
        finally {
            client.SendOwned = null;
            client.DrainRequested = null;
        }
    }

    private static Task CloseOutput(WebSocket socket, WebSocketCloseStatus status, CancellationToken token) =>
        socket.State is WebSocketState.Open or WebSocketState.CloseReceived
            ? socket.CloseOutputAsync(status, null, token)
            : Task.CompletedTask;

    private async Task<WebSocketCloseStatus> ReceiveMessages(WebSocket socket, GameClient client, Task draining, CancellationToken cancellation)
    {
        var pool = ArrayPool<byte>.Shared;
        var initial = pool.Rent(8192);
        var buffer = initial;
        var length = 0;
        var emptyFragments = 0;

        try {
            while (!draining.IsCompleted) {
                // At the limit one spare byte distinguishes overflow from an empty final fragment.
                var remaining = Math.Min(buffer.Length, GameClient.MaxReceiveChunk + 1) - length;
                var result = await socket.ReceiveAsync(buffer.AsMemory(length, remaining), cancellation);

                if (draining.IsCompleted) {
                    break;
                }

                if (result.MessageType == WebSocketMessageType.Close) {
                    return socket.CloseStatus ?? WebSocketCloseStatus.NormalClosure;
                }

                if (result.MessageType != WebSocketMessageType.Binary) {
                    return WebSocketCloseStatus.InvalidMessageType;
                }

                length += result.Count;

                if (length > GameClient.MaxReceiveChunk) {
                    client.CloseOverLimit("receive buffer");

                    return WebSocketCloseStatus.MessageTooBig;
                }

                if (result.EndOfMessage && length > 0) {
                    if (!client.Closed.IsCancellationRequested) {
                        client.OnReceived(buffer, 0, length);
                    }

                    if (buffer != initial) {
                        _receiveBuffers.Return(buffer);
                        buffer = initial;
                    }

                    length = 0;
                    emptyFragments = 0;
                }
                else if (result.Count == 0 && ++emptyFragments > EmptyFragmentLimit) {
                    return WebSocketCloseStatus.PolicyViolation;
                }
                else if (length == buffer.Length) {
                    var larger = _receiveBuffers.TryRent(Math.Min(length * 2, GameClient.MaxReceiveChunk + 1));

                    if (larger == null) {
                        client.CloseOverLimit("shared receive buffer");

                        return WebSocketCloseStatus.PolicyViolation;
                    }

                    buffer.CopyTo(larger, 0);

                    if (buffer != initial) {
                        _receiveBuffers.Return(buffer);
                    }

                    buffer = larger;
                }
            }

            return WebSocketCloseStatus.NormalClosure;
        }
        finally {
            if (buffer != initial) {
                _receiveBuffers.Return(buffer);
            }

            pool.Return(initial, clearArray: true);
        }
    }

    // The supervisor owns process signals and stops this listener.
    private sealed class EmulatorOwnedLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
