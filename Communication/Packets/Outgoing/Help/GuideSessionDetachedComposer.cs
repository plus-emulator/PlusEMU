using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>The receiver is no longer part of a help session or request.</summary>
public sealed class GuideSessionDetachedComposer : IServerPacket
{
    public uint MessageId => ServerPacketHeader.GuideSessionDetachedComposer;

    public void Compose(IOutgoingPacket packet) { }
}
