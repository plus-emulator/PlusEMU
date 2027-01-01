using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>A request for help or a chat review ended without a result.</summary>
public sealed class GuideSessionErrorComposer(HelpError error) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.GuideSessionErrorComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteInteger((int)error);
}
