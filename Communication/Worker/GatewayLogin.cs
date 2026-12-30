using Plus.Communication.Abstractions;
using Plus.Communication.Packets.Incoming;
using Plus.HabboHotel.GameClients;
using Plus.Plugin.Protocol;

namespace Plus.Communication.Worker;

// The gateway holds its connection lock for every call. Once authenticated, packets bypass this buffer.
internal sealed class GatewayLogin(Guid id, GameSendBudget budget)
{
    private const int MessageCost = 128;
    private readonly List<GameMessage> _pending = [];
    private bool _accepted;
    private bool _identityConfirmed;
    private int _traffic;
    private int _retained;

    internal bool TicketSent { get; private set; }
    internal bool HoldingTicket { get; private set; }

    internal bool Forward(FrameConnection? worker, uint header, Memory<byte> data)
    {
        var identity = header == ClientPacketHeader.UniqueIdEvent;
        var ticket = header == ClientPacketHeader.SSOTicketEvent;
        var pipelined = worker != null && (TicketSent || HoldingTicket);

        if (!pipelined && !identity && !ticket && header is not (ClientPacketHeader.PongEvent or ClientPacketHeader.VersionCheckEvent)) {
            return true;
        }

        _traffic += data.Length;

        if (_traffic > GameClient.ReceiveBufferLimit) {
            return false;
        }

        // Retain the identity until the worker confirms it. Never replay a sent ticket.
        var rememberIdentity = identity && !_identityConfirmed && !_pending.Any(message => message.Number == header);

        if (rememberIdentity && !Hold(header, data)) {
            return false;
        }

        if (_accepted && worker != null && worker.Send(new GameMessage(Operation.Packet, id, header, data))) {
            TicketSent |= ticket;

            return true;
        }

        if (ticket) {
            if (TicketSent || HoldingTicket) {
                return true;
            }

            HoldingTicket = Hold(header, data);

            return HoldingTicket;
        }

        return identity || !pipelined || _accepted || Hold(header, data);
    }

    private bool Hold(uint header, Memory<byte> data)
    {
        var cost = data.Length + MessageCost;

        if (cost > GameClient.ReceiveBufferLimit - _retained || !budget.TryReserve(cost, _retained, _pending.Count)) {
            return false;
        }

        try {
            _pending.Add(new(Operation.Packet, id, header, data.ToArray()));
            _retained += cost;

            return true;
        }
        catch {
            budget.Release(cost);
            throw;
        }
    }

    internal void Accept(FrameConnection worker)
    {
        if (_accepted) {
            return;
        }

        foreach (var message in _pending) {
            if (!worker.Send(message)) {
                break;
            }

            if (message.Number == ClientPacketHeader.SSOTicketEvent) {
                TicketSent = true;
                HoldingTicket = false;
            }
        }

        _accepted = true;
        DiscardSent();
    }

    internal void Reopen()
    {
        _accepted = false;
        TicketSent = false;
        DiscardSent();
    }

    internal void ConfirmIdentity()
    {
        _identityConfirmed = true;
        DiscardSent();
    }

    internal void Clear()
    {
        budget.Release(_retained, _pending.Count);
        _pending.Clear();
        _retained = 0;
    }

    private void DiscardSent()
    {
        // Nothing behind an unsent ticket has reached a worker yet.
        if (HoldingTicket) {
            return;
        }

        for (var i = _pending.Count - 1; i >= 0; i--) {
            var message = _pending[i];

            if (message.Number == ClientPacketHeader.UniqueIdEvent && !_identityConfirmed) {
                continue;
            }

            var cost = message.Data.Length + MessageCost;
            budget.Release(cost);
            _retained -= cost;
            _pending.RemoveAt(i);
        }
    }
}
