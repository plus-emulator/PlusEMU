using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Newcomers;

public sealed class IsFirstLoginOfDayComposer(bool isFirst) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.IsFirstLoginOfDayComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteBoolean(isFirst);
}
