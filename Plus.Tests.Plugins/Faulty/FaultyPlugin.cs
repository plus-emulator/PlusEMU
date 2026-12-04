using Plus.Plugin;

namespace Plus.Tests.Plugins.Faulty;

/// <summary>A plugin that fails on request. The file mode.txt in its data folder picks a failure at start.</summary>
public sealed class FaultyPlugin : PluginBase
{
    public override ValueTask StartAsync(IPluginContext context, CancellationToken cancellation)
    {
        var modeFile = Path.Combine(context.Plugin.DataDirectory, "mode.txt");

        switch (File.Exists(modeFile) ? File.ReadAllText(modeFile).Trim() : "") {
            case "throw":
                throw new InvalidOperationException("start failed on purpose");
            case "hang":
                Thread.Sleep(Timeout.Infinite);
                break;
        }

        return ValueTask.CompletedTask;
    }
}

[Command("fault", Description = "Fails in the way you name")]
public sealed class FaultCommand : ICommand
{
    public async ValueTask ExecuteAsync(CommandContext context)
    {
        switch (context.Arguments.Count > 0 ? context.Arguments[0] : "") {
            case "throw":
                throw new InvalidOperationException("command failed on purpose");
            case "hang":
                Thread.Sleep(Timeout.Infinite);
                break;
            case "overflow":
                Overflow(1);
                break;
            case "failfast":
                Environment.FailFast("fail fast on purpose");
                break;
            case "exit":
                Environment.Exit(3);
                break;
            case "orphan":
                // The plugin leaves a process of its own behind and then ends its host.
                System.Diagnostics.Process.Start("sleep", "25");
                Environment.FailFast("fail fast with a child process on purpose");
                break;
            case "spam":
                Console.Out.Write(new string('x', 600_000));
                Console.Out.Write('\n');
                Console.Out.Flush();
                context.Reply("spammed");
                break;
            case "hanglater":
                _ = HangLater();
                context.Reply("later");
                break;
            case "memory":
                var blocks = new List<byte[]>();

                while (true) {
                    blocks.Add(GC.AllocateUninitializedArray<byte>(8 * 1024 * 1024));
                    blocks[^1].AsSpan().Fill(1);
                }
            case "flood":
                var refused = 0;

                for (var i = 0; i < 20_000; i++) {
                    try {
                        await context.Player.WhisperAsync("flood " + i);
                    }
                    catch (PluginCallException e) when (e.Error == CallError.RateLimited) {
                        refused++;
                    }
                }

                // The flood used up the plugin's calls for this second, so the last message is sent until it gets through.
                while (true) {
                    try {
                        await context.Player.WhisperAsync($"refused {refused}");

                        break;
                    }
                    catch (PluginCallException e) when (e.Error == CallError.RateLimited) {
                        await Task.Delay(50);
                    }
                }

                break;
            default:
                context.Reply("ok");
                break;
        }
    }

    private static async Task HangLater()
    {
        await Task.Delay(50);
        Thread.Sleep(Timeout.Infinite);
    }

    private static int Overflow(int depth) => Overflow(depth + 1) + depth;
}
