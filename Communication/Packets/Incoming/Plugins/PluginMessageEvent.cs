using Plus.HabboHotel.GameClients;
using Plus.Plugins;

namespace Plus.Communication.Packets.Incoming.Plugins;

/// <summary>A named message from a client part: the name, the request number, then the JSON body with its own length.</summary>
internal sealed class PluginMessageEvent(IGamePlugins? plugins = null) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        if (plugins == null || session.SkipsClientExtensions || session.GetHabbo() is not { } habbo) {
            return Task.CompletedTask;
        }

        string name;
        int request;
        int length;

        // A broken packet is only dropped. It is not a reason to close the connection of a player who logged in.
        try {
            name = packet.ReadString();
            request = packet.ReadInt();
            length = packet.ReadInt();
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException or EndOfStreamException) {
            return Task.CompletedTask;
        }

        var rest = packet.Buffer.Span;

        if (length >= 0 && length <= rest.Length) {
            plugins.ClientMessage(habbo, name, request, rest[..length]);
        }

        return Task.CompletedTask;
    }
}
