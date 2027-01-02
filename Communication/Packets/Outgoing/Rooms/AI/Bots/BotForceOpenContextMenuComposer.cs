using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Rooms.AI.Bots;

/// <summary>Opens the menu of a bot without a click.</summary>
public sealed class BotForceOpenContextMenuComposer(int botId) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.BotForceOpenContextMenuComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteInteger(botId);
}
