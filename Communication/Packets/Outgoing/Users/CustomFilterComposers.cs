using System.Collections.Immutable;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Users;

public enum CustomFilterChange
{
    Refused = 0, Added = 1, Removed = 3
}

public sealed class CustomFilterResultComposer(ImmutableArray<string> words) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.CustomFilterResultComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(words.Length);

        foreach (var word in words) {
            packet.WriteString(word);
        }
    }
}

public sealed class ModifyCustomFilterResultComposer(CustomFilterChange change, string word) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.ModifyCustomFilterResultComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger((int)change);
        packet.WriteString(word);
    }
}
