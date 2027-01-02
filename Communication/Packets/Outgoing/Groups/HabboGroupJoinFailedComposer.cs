using Plus.HabboHotel.GameClients;
namespace Plus.Communication.Packets.Outgoing.Groups;

/// <summary>
/// Reasons: 0 full, 1 membership limit, 2 closed group, 3 requests closed, 4 HC needed for more groups. 5 and 6 tell a manager about the
/// user he accepts: 5 needs HC for more groups, 6 has reached the membership limit.
/// </summary>
public sealed class HabboGroupJoinFailedComposer(int reason) : IServerPacket
{
    public const int Full = 0;
    public const int MembershipLimit = 1;
    public const int Closed = 2;
    public const int RequestsClosed = 3;
    public const int ClubRequired = 4;
    public const int MemberClubRequired = 5;
    public const int MemberMembershipLimit = 6;

    public uint MessageId => ServerPacketHeader.HabboGroupJoinFailedComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteInteger(reason);
}
