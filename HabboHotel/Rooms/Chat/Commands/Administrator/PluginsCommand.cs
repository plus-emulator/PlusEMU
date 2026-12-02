using Microsoft.Extensions.DependencyInjection;
using Plus.Core;
using Plus.HabboHotel.GameClients;
using Plus.Plugins;

namespace Plus.HabboHotel.Rooms.Chat.Commands.Administrator;

/// <summary>Lets staff see the plugins and stop or restart one. Switching a plugin on and reading the folder again stay with the server console.</summary>
internal class PluginsCommand(IServiceProvider services) : IChatCommand
{
    public string Key => "plugins";

    public string Parameters => "list | info %id% | disable %id% | restart [%id%]";

    public string Description => "Shows the plugins and stops or restarts one.";

    public void Execute(GameClient session, Room room, string[] parameters) => throw new NotImplementedException();
}
