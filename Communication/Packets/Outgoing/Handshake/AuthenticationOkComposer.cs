using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Newcomers;

namespace Plus.Communication.Packets.Outgoing.Handshake;

/// <summary>
/// Account id, suggested login actions (shorts), identity id.
/// Accounts have no separate identity, so the user id fills both ids.
/// </summary>
public class AuthenticationOkComposer(int userId, IReadOnlyList<LoginAction>? actions = null) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.AuthenticationOkComposer;

    public void Compose(IOutgoingPacket packet)
    {
        var suggested = actions ?? [];

        packet.WriteInteger(userId);
        packet.WriteInteger(suggested.Count);

        foreach (var action in suggested) {
            packet.WriteShort((short)action);
        }

        packet.WriteInteger(userId);
    }
}
