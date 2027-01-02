using System.Collections.Immutable;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation.Sanctions;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <param name="Next">The measure that follows. Only the last sanction names it.</param>
public sealed record OwnSanction(SanctionStep Step, string Text, int ProbationDays, int ProbationHoursLeft, SanctionStep? Next);

public sealed class SanctionStatusComposer(ImmutableArray<OwnSanction> sanctions) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.SanctionStatusComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(sanctions.Length);

        foreach (var sanction in sanctions) {
            WriteStep(packet, sanction.Step, sanction.ProbationDays);
            packet.WriteString(sanction.Text);
            packet.WriteBoolean(sanction.Next != null);
            packet.WriteInteger(sanction.ProbationHoursLeft);
            WriteStep(packet, sanction.Next, sanction.ProbationDays);
        }
    }

    private static void WriteStep(IOutgoingPacket packet, SanctionStep? step, int probationDays)
    {
        packet.WriteString(step?.Name ?? "");
        packet.WriteInteger(step?.Hours ?? 0);
        packet.WriteInteger(step == null ? 0 : probationDays);
    }
}
