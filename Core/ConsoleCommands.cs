using Microsoft.Extensions.Logging;
using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.HabboHotel.GameClients;
using Plus.Plugins;

namespace Plus.Core;

public static class ConsoleCommands
{
    private static ILogger? _logger;
    private static ILogger Logger => _logger ?? throw new InvalidOperationException("Configure logging before use.");
    private static IGameClientManager? _clients;
    private static IGameClientManager Clients => _clients ?? throw new InvalidOperationException("Configure console commands before use.");
    private static IPlannedShutdown? _plannedShutdown;
    private static IPluginService? _plugins;

    public static void Configure(ILoggerFactory loggerFactory, IGameClientManager clients, IPlannedShutdown? plannedShutdown = null, IPluginService? plugins = null)
    {
        _logger = loggerFactory.CreateLogger(typeof(ConsoleCommands).FullName!);
        _clients = clients;
        _plannedShutdown = plannedShutdown;
        _plugins = plugins;
    }

    public static void InvokeCommand(string inputData)
    {
        if (string.IsNullOrEmpty(inputData)) {
            return;
        }

        try {
            var parameters = inputData.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            switch (parameters[0].ToLower()) {
                case "stop":
                case "shutdown": {
                        if (parameters.Length > 1) {
                            SchedulePlannedShutdown(parameters[1..]);
                            break;
                        }

                        Logger.LogWarning("The server is saving users furniture, rooms, etc. WAIT FOR THE SERVER TO CLOSE, DO NOT EXIT THE PROCESS IN TASK MANAGER!!");
                        PlusEnvironment.PerformShutDown();
                        break;
                    }
                case "alert": {
                        var notice = inputData.Substring(6);
                        Clients.SendPacket(new BroadcastMessageAlertComposer($"{PlusEnvironment.LanguageManager.TryGetValue("server.console.alert")}\n\n{notice}"));
                        Logger.LogInformation("Alert successfully sent.");
                        break;
                    }
                case "plugins": {
                        if (_plugins == null) {
                            Logger.LogError("Plugins are not available.");
                            break;
                        }

                        RunPlugins(_plugins, parameters[1..], Logger, Console.Out);
                        break;
                    }
                default: {
                        Logger.LogError("{Command} is an unknown or unsupported command. Type help for more information", parameters[0].ToLower());
                        break;
                    }
            }
        }
        catch (Exception e) {
            Logger.LogError(e, "Error in command [{Input}]", inputData);
        }
    }

    internal static void RunPlugins(IPluginService plugins, string[] words, ILogger logger, TextWriter console)
    {
        // The words and the answer of a purge can hold the code that lets it run, and that code goes in no log.
        var secret = words is [var first, ..] && first.Equals("purge", StringComparison.OrdinalIgnoreCase);

        try {
            foreach (var line in plugins.RunCommandAsync(words, staff: false).GetAwaiter().GetResult()) {
                if (secret) {
                    console.WriteLine(line);
                }
                else {
                    logger.LogInformation("{Line}", line);
                }
            }
        }
        catch (Exception e) {
            logger.LogError(e, "Error in command [{Input}]", secret ? "plugins purge" : string.Join(' ', words.Prepend("plugins")));
        }
    }

    private static void SchedulePlannedShutdown(string[] arguments)
    {
        if (!PlannedShutdown.TryParse(arguments, out var minutes, out var durationMinutes)) {
            Logger.LogError("Usage: shutdown <minutes> [duration in minutes]");

            return;
        }

        if (_plannedShutdown?.TrySchedule(minutes, durationMinutes) != true) {
            Logger.LogError("The shutdown was not scheduled. Use 1 to {Max} minutes and a duration of 0 or more. Only one shutdown can be pending.",
                PlannedShutdown.MaxMinutes);

            return;
        }

        Logger.LogWarning("Every user was warned. The server shuts down in {Minutes} minutes.", minutes);
    }
}
