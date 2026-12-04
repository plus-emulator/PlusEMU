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

    // The work can take seconds, for example a restart. So the command returns at once and the answer comes as a notice.
    public void Execute(GameClient session, Room room, string[] parameters) => _ = RunAsync(session, parameters);

    private async Task RunAsync(GameClient session, string[] words)
    {
        try {
            // The plugin service needs the command list, so it cannot be a constructor parameter of a command.
            var lines = await services.GetRequiredService<IPluginService>().RunCommandAsync(words, staff: true);
            session.SendNotification(string.Join("\n", lines));
        }
        catch (Exception e) {
            ExceptionLogger.LogException(e);
            session.SendWhisper("The plugins command failed. The emulator log has the reason.");
        }
    }
}
