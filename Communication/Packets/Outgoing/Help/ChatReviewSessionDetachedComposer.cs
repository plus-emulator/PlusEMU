using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>The receiver is no longer part of a chat review.</summary>
public sealed class ChatReviewSessionDetachedComposer : IServerPacket
{
    public uint MessageId => ServerPacketHeader.ChatReviewSessionDetachedComposer;

    public void Compose(IOutgoingPacket packet) { }
}
