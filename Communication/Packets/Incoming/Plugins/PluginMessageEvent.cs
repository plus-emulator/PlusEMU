using Plus.HabboHotel.GameClients;
using Plus.Plugins;

namespace Plus.Communication.Packets.Incoming.Plugins;

/// <summary>A named message from a client part: the name, the request number, then the JSON body with its own length.</summary>
internal sealed class PluginMessageEvent(IGamePlugins? plugins = null) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet) => Task.CompletedTask;
}
