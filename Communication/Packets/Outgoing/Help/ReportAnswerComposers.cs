using System.Collections.Immutable;
using Plus.Communication.Packets.Outgoing.Quests;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation.Reports;

namespace Plus.Communication.Packets.Outgoing.Help;

/// <summary>A report arrived. Without a text the client thanks the player in its own words.</summary>
public sealed class CallForHelpResultComposer(string message = "") : IServerPacket
{
    public uint MessageId => ServerPacketHeader.CallForHelpResultComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(0);
        packet.WriteString(message);
    }
}

/// <summary>Staff answer the player who sent a report.</summary>
public sealed class CallForHelpReplyComposer(string message) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.CallForHelpReplyComposer;
    public void Compose(IOutgoingPacket packet) => packet.WriteString(message);
}

/// <summary>A muted player cannot send a report.</summary>
public sealed class CallForHelpDisabledNotifyComposer(string infoUrl) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.CallForHelpDisabledNotifyComposer;
    public void Compose(IOutgoingPacket packet) => packet.WriteString(infoUrl);
}

public sealed class CallForHelpPendingCallsDeletedComposer : IServerPacket
{
    public uint MessageId => ServerPacketHeader.CallForHelpPendingCallsDeletedComposer;
    public void Compose(IOutgoingPacket packet) { }
}

/// <summary>Per report: id, time sent, text, topic, name of the player, time decided, sanctioned, decided by a machine, appeal, time appealed, time of that decision. Times are in milliseconds, -1 for none.</summary>
public sealed class MyReportStatusComposer(ImmutableArray<PlayerReport> reports) : IServerPacket
{
    private const long NoTime = -1;
    public uint MessageId => ServerPacketHeader.MyReportStatusComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(reports.Length);

        foreach (var report in reports) {
            DailyTaskWireWriter.WriteLong(packet, report.Id);
            WriteTime(packet, report.CreatedAt);
            packet.WriteString(report.Message);
            packet.WriteInteger(report.TopicId);
            packet.WriteString(report.ReportedName);
            WriteTime(packet, report.DecidedAt);
            packet.WriteBoolean(report.Appeal == AppealState.None ? report.HadSanction : report.AppealHadSanction);
            packet.WriteBoolean(false);
            packet.WriteByte((byte)report.Appeal);
            WriteTime(packet, report.AppealedAt);
            WriteTime(packet, report.AppealDecidedAt);
        }
    }

    private static void WriteTime(IOutgoingPacket packet, DateTimeOffset? time) =>
        DailyTaskWireWriter.WriteLong(packet, time?.ToUnixTimeMilliseconds() ?? NoTime);
}
