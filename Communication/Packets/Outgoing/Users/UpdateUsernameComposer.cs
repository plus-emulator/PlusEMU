using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Users;

/// <summary>The result of a name change, the name, and name suggestions.</summary>
public class UpdateUsernameComposer(string username, NameChangeError error = NameChangeError.None) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.UpdateUsernameComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger((int)error);
        packet.WriteString(username);
        packet.WriteInteger(0);
    }
}
