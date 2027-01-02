using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;

namespace Plus.Tests.Plugins.Saver;

/// <summary>Counts chat lines per player and changes the rows again in its stop code, so the tests can check the saves around a stop.</summary>
public sealed class SaverPlugin : PluginBase
{
    private IPlayers _players = null!;
    private string _folder = "";

    public override ValueTask StartAsync(IPluginContext context, CancellationToken cancellation)
    {
        _players = context.Services.GetRequiredService<IPlayers>();
        _folder = context.Plugin.DataDirectory;

        return ValueTask.CompletedTask;
    }

    /// <summary>The file stop.txt says what the stop code does with the rows.</summary>
    public override async ValueTask StopAsync(CancellationToken cancellation)
    {
        var wish = Path.Combine(_folder, "stop.txt");
        var mode = File.Exists(wish) ? File.ReadAllText(wish) : "";
        File.AppendAllText(Path.Combine(_folder, "stops.txt"), mode + "\n");

        foreach (var player in _players.Online) {
            var counts = player.Data<Counts>();
            counts.Text = mode switch { "change" => "stopped", "bad" => new string('y', 300), "throws" => "throws", _ => counts.Text };
        }

        if (mode == "loose") {
            _ = WorkOnAsync();
            await Task.Delay(300, CancellationToken.None);
        }
    }

    /// <summary>Work that nobody waits for. Each part of it runs on the queue of the plugin.</summary>
    private async Task WorkOnAsync()
    {
        for (var i = 0; i < 40; i++) {
            await Task.Delay(50, CancellationToken.None);
            File.WriteAllText(Path.Combine(_folder, "loose.txt"), i.ToString(CultureInfo.InvariantCulture));
        }
    }
}

[PlayerData("counts")]
public sealed class Counts
{
    public PlayerId PlayerId { get; set; }
    public long Chats { get; set; }

    /// <summary>A row that cannot be read while it has the text "throws".</summary>
    public string Text { get => field == "throws" ? throw new InvalidOperationException("the row failed on purpose") : field; set; } = "";
}

public sealed class ChatHandler : IEventHandler<PlayerChatted>
{
    public ValueTask HandleAsync(PlayerChatted e, EventContext context)
    {
        var counts = e.Player.Data<Counts>();
        counts.Chats++;
        counts.Text = e.Text;

        return ValueTask.CompletedTask;
    }
}

[Schedule("00:00:00.250")]
public sealed class TickJob(PluginInfo plugin) : IScheduledJob
{
    public ValueTask RunAsync(CancellationToken cancellation)
    {
        File.AppendAllText(Path.Combine(plugin.DataDirectory, "ticks.txt"), ".");

        return ValueTask.CompletedTask;
    }
}

[Command("saver")]
public sealed class SaverCommand : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context)
    {
        var counts = context.Player.Data<Counts>();
        context.Reply($"chats={counts.Chats} text={counts.Text}");

        return ValueTask.CompletedTask;
    }
}
