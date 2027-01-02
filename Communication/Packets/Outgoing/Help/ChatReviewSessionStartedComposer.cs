using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>The voting starts: the time to vote and the chat to review.</summary>
public sealed class ChatReviewSessionStartedComposer(int votingSeconds, string record) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.ChatReviewSessionStartedComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(votingSeconds);
        packet.WriteString(record);
    }
}
