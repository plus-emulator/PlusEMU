using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Catalog;

public sealed class TargetedOfferNotFoundComposer : IServerPacket
{
    public uint MessageId => ServerPacketHeader.TargetedOfferNotFoundComposer;

    public void Compose(IOutgoingPacket packet) => throw new NotImplementedException();
}
