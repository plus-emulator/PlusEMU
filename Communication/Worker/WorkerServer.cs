using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Incoming;
using Plus.Communication.Revisions;
using Plus.Core;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Users.Authentication;
using Plus.Plugin.Protocol;

namespace Plus.Communication.Worker;

internal sealed class WorkerServer(FrameConnection pipe, IPacketManager packets, IRevisionsCache revisions, FlashPacketFactory factory,
    ILogger<GameClient> logger, ISsoLoginService login, IRoomManager rooms, WorkerStart start, PlannedShutdown shutdown) : IGameServer, IFrameHandler
{
    private readonly WorkerPacketWriter _broadcasts = new(pipe);
    private readonly Dictionary<Guid, Client> _clients = [];
    private readonly SemaphoreSlim _resumes = new(4);

    public bool Start()
    {
        shutdown.Scheduled += plan => pipe.Send(new GameMessage(Operation.Schedule, Data: JsonSerializer.SerializeToUtf8Bytes(plan)));

        if (start.Pending != null) {
            shutdown.Resume(start.Pending);
        }

        pipe.Start(this);

        return pipe.Send(new GameMessage(Operation.Ready, Number: Debugger.IsAttached ? 1u : 0));
    }

    public bool Stop()
    {
        pipe.Dispose();

        return true;
    }

    public void OnClosed(Exception? error) => PlusEnvironment.ShutDownAfterCrash(error);

    public void OnFrame(MessageKind kind, ReadOnlySpan<byte> body)
    {
        if (PlusEnvironment.Stopping) {
            if (!PlusEnvironment.Crashed) {
                pipe.Send(new GameMessage(Operation.Stop));
            }

            return;
        }

        var message = WireCodec.Decode<GameMessage>(body);

        switch (message.Kind) {
            case Operation.Open:
                Open(message.Client, JsonSerializer.Deserialize<OpenClient>(message.Data.Span)!);
                break;
            case Operation.Packet:
                if (_clients.TryGetValue(message.Client, out var client)) {
                    client.QueuePacket(message.Data.Length, () => client.HandlePacket(message.Number, message.Data));
                }

                break;
            case Operation.Close:
                if (_clients.Remove(message.Client, out var closed)) {
                    closed.OnTransportDisconnected();
                }

                break;
            case Operation.CheckHealth:
                rooms.CheckHealth(room => AnswerHealthCheck(room, message.Number != 0));
                break;
            case Operation.ConsoleLine:
                _ = Task.Run(() => ConsoleCommands.InvokeCommand(Encoding.UTF8.GetString(message.Data.Span)));
                break;
            case Operation.Stop:
                PlusEnvironment.PerformShutDown();
                break;
        }
    }

    private void AnswerHealthCheck(uint? room, bool hostDebugging)
    {
        if (room.HasValue && !hostDebugging && !Debugger.IsAttached) {
            pipe.Send(new GameMessage(Operation.StuckRoom, Number: room.Value));
            PlusEnvironment.ShutDownAfterCrash(null);
        }
        else {
            pipe.Send(new GameMessage(Operation.Healthy, Number: Debugger.IsAttached ? 1u : 0));
        }
    }

    private void Open(Guid id, OpenClient open)
    {
        var client = new Client(this, factory, logger, open.Flash)
        {
            Id = id,
            Revision = revisions.InternalRevision,
            RemoteAddress = new(IPAddress.Parse(open.Address), open.Visitor),
            IsOlderClient = open.Older,
        };
        _clients.Add(id, client);
        client.SendOwned = packet =>
        {
            if (packet.Length > GameClient.SendBufferLimit) {
                client.CloseOverLimit("send buffer");

                return;
            }

            // The pipe copies the packet into its frame before Send returns.
            Send(new(Operation.Packet, id, Data: MemoryMarshal.AsMemory(packet)));
        };
        client.DisconnectRequested = () => Send(new(Operation.Close, id));

        var state = open.State is { } saved ? JsonSerializer.Deserialize<Session>(saved.Span) : null;

        if (state != null) {
            client.RecordMachineId(state.MachineId);
            client.TryStartHandshakeStep(HandshakeStep.UniqueId);
        }

        if (state is { UserId: > 0 }) {
            var blocked = start.BlockedRooms.TryGetValue(state.RoomId, out var until) && until > DateTimeOffset.UtcNow;
            client.QueuePacket(0, () => Resume(client, state.UserId, open.HotelView || blocked ? 0 : state.RoomId));
        }
        else {
            Send(new(Operation.Open, id));
        }
    }

    internal async Task Resume(GameClient client, int userId, uint roomId)
    {
        try {
            await _resumes.WaitAsync(client.Closed);

            try {
                if (!client.Closed.IsCancellationRequested) {
                    await login.Resume(client, userId, roomId);
                }
            }
            finally {
                _resumes.Release();
            }
        }
        catch (OperationCanceledException) when (client.Closed.IsCancellationRequested) { }
    }

    public async Task PacketReceived(GameClient client, uint messageId, IIncomingPacket packet)
    {
        await packets.TryExecutePacket(client, messageId, packet);

        if (messageId == ClientPacketHeader.UniqueIdEvent && !client.IsAuthenticated) {
            client.UpdateResumeState();
        }
    }

    private void Send(GameMessage message)
    {
        if (!PlusEnvironment.Crashed) {
            pipe.Send(message);
        }
    }

    private sealed record Session(int UserId, string MachineId, uint RoomId);

    private sealed class Client(WorkerServer server, FlashPacketFactory factory, ILogger<GameClient> logger, bool flash)
        : FlashGameClient(server, factory, logger)
    {
        internal override bool SkipsClientExtensions => flash;

        internal override bool TrySendShared(ReadOnlyMemory<byte> packet)
        {
            if (packet.Length > SendBufferLimit) {
                CloseOverLimit("send buffer");
            }
            else if (!PlusEnvironment.Crashed) {
                server._broadcasts.Send(Id, packet);
            }

            return true;
        }

        internal override void UpdateResumeState()
        {
            var user = GetHabbo();
            var state = new Session(user?.Id ?? 0, RecordedMachineId, user?.CurrentRoom?.Id ?? 0);
            server.Send(new(user == null ? Operation.Identity : Operation.Resume, Id, Data: JsonSerializer.SerializeToUtf8Bytes(state)));
        }
    }
}
