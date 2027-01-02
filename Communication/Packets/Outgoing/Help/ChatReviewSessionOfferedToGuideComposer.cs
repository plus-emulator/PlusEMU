using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>Asks a guardian to review a chat.</summary>
public sealed class ChatReviewSessionOfferedToGuideComposer(int answerSeconds) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.ChatReviewSessionOfferedToGuideComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteInteger(answerSeconds);
}
