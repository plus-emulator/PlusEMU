using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Moderation.Sanctions;

namespace Plus.Communication.Packets.Outgoing.Moderation;

public sealed class ModeratorCautionComposer(string message, string url) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.ModeratorCautionComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteString(message);
        packet.WriteString(url);
    }
}

/// <summary>Why a player cannot enter, when the ban is not on their own account.</summary>
public sealed class UserBannedComposer(string message) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.UserBannedComposer;
    public void Compose(IOutgoingPacket packet) => packet.WriteString(message);
}

/// <summary>The ban of the player's own account. The client writes the text around the reason and the end.</summary>
public sealed class BanInfoComposer(ModerationBanType type, string reason, int secondsLeft) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.BanInfoComposer;

    public static BanInfoComposer Account(string reason, DateTimeOffset? expiresAt, DateTimeOffset now) =>
        new(ModerationBanType.Username, reason, expiresAt is { } end ? (int)Math.Clamp((end - now).TotalSeconds, 0, int.MaxValue) : -1);

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteShort((short)type);
        packet.WriteString(reason);
        packet.WriteInteger(secondsLeft);
        packet.WriteString("");
    }
}

/// <summary>The measure that staff see next to a topic. Only a measure on the account exists.</summary>
public sealed class CfhSanctionComposer(int reportId, int userId, SanctionStep step, int probationDays) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.CfhSanctionComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(reportId);
        packet.WriteInteger(userId);
        packet.WriteString(step.Name);
        packet.WriteInteger(step.Hours);
        packet.WriteInteger(probationDays);
        packet.WriteBoolean(false);
        packet.WriteString("");
        packet.WriteString("");
    }
}
