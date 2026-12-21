using Plus.HabboHotel.Friends;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.FriendList;

/// <summary>A console message in a chat. The sender gets their own message back with its confirmation id.</summary>
public sealed class NewConsoleMessageComposer(int chatId, ConsoleMessage message, int confirmationId = 0) : IServerPacket
{
    private const int TextContent = 0;
    private const int HabbiconContent = 1;

    public uint MessageId => ServerPacketHeader.NewConsoleMessageComposer;

    public void Compose(IOutgoingPacket packet) => throw new NotImplementedException();

    internal static void WriteContent(IOutgoingPacket packet, ConsoleContent content) => throw new NotImplementedException();
}
