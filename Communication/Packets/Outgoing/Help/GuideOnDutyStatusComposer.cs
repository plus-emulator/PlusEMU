using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Helpers;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>The duty of the helper who receives it, and how many players are on duty per kind of work.</summary>
public sealed class GuideOnDutyStatusComposer(bool onDuty, HelperCounts counts) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.GuideOnDutyStatusComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteBoolean(onDuty);
        packet.WriteInteger(counts.Guides);
        packet.WriteInteger(counts.Helpers);
        packet.WriteInteger(counts.Guardians);
    }
}
