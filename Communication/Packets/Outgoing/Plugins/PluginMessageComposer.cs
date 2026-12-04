using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Plugins;

/// <summary>A named message to a client part: the name, the request number, then the JSON body with its own length.</summary>
internal sealed class PluginMessageComposer(string name, int request, ReadOnlyMemory<byte> body) : IServerPacket, IClientExtensionPacket
{
    public uint MessageId => ServerPacketHeader.PluginMessageComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteString(name);
        packet.WriteInteger(request);
        packet.WriteInteger(body.Length);
        packet.WriteBytes(body.Span);
    }
}
