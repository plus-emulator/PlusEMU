using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Rooms.Chat;

public class ShoutComposer : IServerPacket
{
    private readonly int _virtualId;
    private readonly string _message;
    private readonly int _emotion;
    private readonly int _colour;
    private readonly int _receiverVirtualId;
    private readonly int? _speechIndicator;

    public uint MessageId => ServerPacketHeader.ShoutComposer;

    /// <param name="speechIndicator">The colour index of the speech visibility indicator, or null for none.</param>
    public ShoutComposer(int virtualId, string message, int emotion, int colour, int receiverVirtualId, int? speechIndicator = null)
    {
        _virtualId = virtualId;
        _message = message;
        _emotion = emotion;
        _colour = colour;
        _receiverVirtualId = receiverVirtualId;
        _speechIndicator = speechIndicator;
    }

    public void Compose(IOutgoingPacket packet)
    {
        RoomChatPacket.Write(packet, _virtualId, _message, _emotion, _colour, _receiverVirtualId, speechIndicator: _speechIndicator);
    }
}
