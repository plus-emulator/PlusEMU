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
    private readonly NitroServerConfiguration _config = options.Value.Validate();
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
            var session = new NitroWebSocketSession(socket, client, _receiveBuffers, clock);
            await session.RunAsync(_budget, _logger, context.RequestAborted);
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException error) {
            _logger.LogDebug(error, "WebSocket closed for connection {ConnectionId}", client.Id);
        }
    }

    // The supervisor owns process signals and stops this listener.
    private sealed class EmulatorOwnedLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
