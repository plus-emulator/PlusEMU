using System.Buffers.Binary;
using System.Net.WebSockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Nitro;
using Plus.Communication.Packets;
using Plus.Communication.Revisions;
using Plus.Core.Composition;
using Plus.HabboHotel.GameClients;
using Xunit;

namespace Plus.Tests;

internal static class NitroTestSupport
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    internal static KestrelNitroServer Start(ServiceProvider provider)
    {
        var server = Assert.IsType<KestrelNitroServer>(provider.GetRequiredService<INitroServer>());
        Assert.True(server.Start());
        Assert.True(server.Port > 0);

        return server;
    }

    internal static ServiceProvider Services(NitroServerConfiguration config, TimeProvider? clock = null, IPacketManager? packets = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(clock ?? TimeProvider.System);
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(config));
        services.AddHostServices();
        services.AddSingleton<IPacketManager>(packets ?? new Echo());
        services.AddSingleton(CatalogSnapshotTestSupport.Proxy<IRevisionsCache>((_, _) => new Revision
        {
            IncomingIdToInternalIdMapping = new Dictionary<uint, uint> { [1] = 2 }
        }));

        return services.BuildServiceProvider();
    }

    internal static async Task<ClientWebSocket> Connect(int port, string? origin = null, string? visitor = null)
    {
        var ws = new ClientWebSocket();

        try {
            if (origin != null) {
                ws.Options.SetRequestHeader("Origin", origin);
            }

            if (visitor != null) {
                ws.Options.SetRequestHeader("X-Real-IP", visitor);
            }

            using var timeout = new CancellationTokenSource(Timeout);
            await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), timeout.Token);

            return ws;
        }
        catch {
            ws.Dispose();

            throw;
        }
    }

    internal static byte[] Frame(int value)
    {
        byte[] frame = [0, 0, 0, 6, 0, 1, 0, 0, 0, 0];
        BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(6), value);

        return frame;
    }

    private sealed class Echo : IPacketManager
    {
        public Task TryExecutePacket(GameClient session, uint messageId, IIncomingPacket packet)
        {
            if (messageId == 2) {
                session.SendEncoded(Frame(packet.ReadInt()));
            }

            return Task.CompletedTask;
        }
    }

    internal static async Task<byte[]> ReceiveBinary(ClientWebSocket socket, CancellationToken token)
    {
        var bytes = new byte[512];
        var length = 0;

        while (true) {
            var result = await socket.ReceiveAsync(bytes.AsMemory(length), token);
            Assert.Equal(WebSocketMessageType.Binary, result.MessageType);
            length += result.Count;

            if (result.EndOfMessage) {
                return bytes[..length];
            }

            Assert.True(length < bytes.Length);
        }
    }

    internal sealed class ConnectionClock : TimeProvider
    {
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource DrainStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly FakeTimeProvider Time = new();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = Time.CreateTimer(callback, state, dueTime, period);

            if (dueTime == GameClient.LoginDeadline) {
                Started.TrySetResult();
            }
            else if (dueTime == GameClient.DrainTimeout) {
                DrainStarted.TrySetResult();
            }

            return timer;
        }
    }

    internal sealed class SessionCapture(Task? wait = null) : IPacketManager
    {
        public TaskCompletionSource<GameClient> Received { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task TryExecutePacket(GameClient session, uint messageId, IIncomingPacket packet)
        {
            Received.TrySetResult(session);

            return wait ?? Task.CompletedTask;
        }
    }
}
