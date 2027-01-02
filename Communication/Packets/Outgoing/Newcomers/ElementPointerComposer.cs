using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Newcomers;

/// <summary>Points an arrow at a named part of the screen. An empty name takes the arrow away.</summary>
public sealed class ElementPointerComposer(string element) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.ElementPointerComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteString(element);
}
