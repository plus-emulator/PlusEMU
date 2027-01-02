using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Moderation;

/// <summary>Tells a player about the ban of their account and closes the connection once the client has the message.</summary>
internal static class BanNotice
{
    public static void Close(GameClient session, string reason, DateTimeOffset? expiresAt, DateTimeOffset now)
    {
        session.Send(BanInfoComposer.Account(reason, expiresAt, now));
        session.DisconnectAfterSends();
    }
}
