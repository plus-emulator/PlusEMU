using Plus.HabboHotel.Friends;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.FriendList;

/// <summary>One page of older console messages, oldest first.</summary>
public sealed class ConsoleMessageHistoryComposer(int chatId, IReadOnlyList<ConsoleMessage> messages) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.ConsoleMessageHistoryComposer;

    public void Compose(IOutgoingPacket packet) => throw new NotImplementedException();
}
