using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;

namespace Plus.Tests.Plugins.Echo;

public sealed class EchoPlugin : PluginBase
{
    private string _dataDirectory = "";

    public override void Configure(IPluginBuilder builder) => builder.Services.AddSingleton<TickCounter>();

    public override ValueTask StartAsync(IPluginContext context, CancellationToken cancellation)
    {
        _dataDirectory = context.Plugin.DataDirectory;
        File.WriteAllText(Path.Combine(_dataDirectory, "started.txt"), context.Plugin.Version);
        File.WriteAllText(Path.Combine(_dataDirectory, "clock.txt"), context.Services.GetService<TimeProvider>()?.GetUtcNow().ToString("O") ?? "none");
        context.Services.GetRequiredService<IPluginLog>().Info("echo started");

        return ValueTask.CompletedTask;
    }

    public override ValueTask StopAsync(CancellationToken cancellation)
    {
        File.WriteAllText(Path.Combine(_dataDirectory, "stopped.txt"), "stopped");

        return ValueTask.CompletedTask;
    }
}

public sealed class TickCounter
{
    private int _ticks;

    public int Ticks => Volatile.Read(ref _ticks);

    public void Tick() => Interlocked.Increment(ref _ticks);
}

[Settings]
public sealed class EchoSettings
{
    public string Prefix { get; set; } = ">";
    public int Repeat { get; set; } = 1;
}

[Texts]
public sealed class EchoTexts
{
    public string Greeting { get; set; } = "Hello {0}";
}

[Command("echo", Description = "Repeats your text")]
public sealed class EchoCommand(ISettings<EchoSettings> settings) : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context)
    {
        var text = settings.Value.Prefix + string.Join(' ', context.Arguments);

        for (var i = 0; i < settings.Value.Repeat; i++) {
            context.Reply(text);
        }

        return ValueTask.CompletedTask;
    }
}

[Command("add", Description = "Adds two numbers", Permission = "echo.add")]
public sealed class AddCommand : ICommand<AddCommand.Numbers>
{
    public sealed record Numbers(int First, int Second, [Rest] string Note = "");

    public ValueTask ExecuteAsync(CommandContext context, Numbers arguments)
    {
        context.Reply($"{arguments.First + arguments.Second}{(arguments.Note.Length > 0 ? " " + arguments.Note : "")}");

        return ValueTask.CompletedTask;
    }
}

[Command("whoami")]
public sealed class WhoAmICommand(ITexts<EchoTexts> texts) : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        await context.Player.WhisperAsync(string.Format(texts.Value.Greeting, $"{context.Player.Name}#{context.Player.Id}"));
    }
}

/// <summary>Reads a permission key in a plugin that handles no event at all.</summary>
[Command("loud")]
public sealed class LoudCommand : ICommand
{
    [PermissionKey]
    private const string LoudKey = "echo.loud";

    public ValueTask ExecuteAsync(CommandContext context)
    {
        context.Reply(context.Player.Has(LoudKey) ? "loud" : "quiet");

        return ValueTask.CompletedTask;
    }
}

[Command("ticks")]
public sealed class TicksCommand(TickCounter counter) : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context)
    {
        context.Reply(counter.Ticks.ToString());

        return ValueTask.CompletedTask;
    }
}

[Schedule("00:00:00.050")]
public sealed class TickJob(TickCounter counter) : IScheduledJob
{
    public ValueTask RunAsync(CancellationToken cancellation)
    {
        counter.Tick();

        return ValueTask.CompletedTask;
    }
}

[HookOptions(Order = 20)]
public sealed class ChatTag : IHook<PlayerChatting>
{
    public void Handle(PlayerChatting e)
    {
        // A call from a hook is a mistake, also when its task is thrown away.
        if (e.Text == "call") {
            _ = e.Player.WhisperAsync("from a hook");
        }

        e.Text += " [echo]";
    }
}

/// <summary>Adds numbers for an RCON client, so the tests can check commands that a website runs.</summary>
[RconCommand("echo.sum")]
public sealed class SumRcon : IRconCommand
{
    public ValueTask<string> ExecuteAsync(IReadOnlyList<string> arguments, CancellationToken cancellation) => arguments switch
    {
        ["boom"] => throw new InvalidOperationException("the RCON command failed on purpose"),
        ["long"] => new(new string('x', 40_000)),
        _ => new(arguments.Sum(int.Parse).ToString()),
    };
}

/// <summary>A name without the plugin id. The emulator refuses it.</summary>
[RconCommand("sum")]
public sealed class BareRcon : IRconCommand
{
    public ValueTask<string> ExecuteAsync(IReadOnlyList<string> arguments, CancellationToken cancellation) => new("never");
}

/// <summary>Logs a number of lines of a length: <c>log 3 1000</c>.</summary>
[Command("log")]
public sealed class LogCommand(IPluginLog log) : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context)
    {
        var (count, length) = (int.Parse(context.Arguments[0]), int.Parse(context.Arguments[1]));

        for (var i = 0; i < count; i++) {
            log.Info($"line {i} " + new string('x', length));
        }

        context.Reply("logged");

        return ValueTask.CompletedTask;
    }
}
