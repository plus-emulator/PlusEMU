using Plus.Plugins;

namespace Plus.Communication.RCON.Commands;

public class CommandManager : ICommandManager
{
    /// <summary>
    /// Commands registered for use.
    /// </summary>
    private readonly Dictionary<string, IRconCommand> _commands;
    private readonly IPluginService? _plugins;

    /// <summary>
    /// The default initializer for the CommandManager
    /// </summary>
    public CommandManager(IEnumerable<IRconCommand> commands, IPluginService? plugins = null)
    {
        _commands = commands.ToDictionary(command => command.Key);
        _plugins = plugins;
    }

    /// <summary>
    /// Request the text to parse and check for commands that need to be executed.
    /// </summary>
    /// <param name="data">A string of data split by char(1), the first part being the command and the second part being the parameters.</param>
    /// <returns>True if parsed or false if not.</returns>
    public bool Parse(string data)
    {
        if (data.Length == 0 || string.IsNullOrEmpty(data)) {
            return false;
        }

        var parts = data.Split(Convert.ToChar(1));

        if (parts.Length < 2) {
            return false;
        }

        if (_commands.TryGetValue(parts[0].ToLower(), out var command)) {
            var parameters = parts[1].Split(':');

            return command.TryExecute(parameters).Result;
        }

        return false;
    }

    public IAcknowledgedRconCommand? Acknowledged(string command)
    {
        // A command of the hotel always wins, so a plugin cannot take its place.
        if (_commands.TryGetValue(command, out var registered)) {
            return registered as IAcknowledgedRconCommand;
        }

        return _plugins?.HasRconCommand(command) == true ? new PluginRconCommand(_plugins, command) : null;
    }
}
