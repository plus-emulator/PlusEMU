using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Newcomers;

namespace Plus.Communication.Packets.Outgoing.Newcomers;

public sealed class NoobnessLevelComposer(NoobnessLevel level) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.NoobnessLevelComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteInteger((int)level);
}
