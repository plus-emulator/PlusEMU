using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Catalog;

public sealed class PurchaseNotAllowedComposer(PurchaseNotAllowedReason reason) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.PurchaseNotAllowedComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteInteger((int)reason);
}
