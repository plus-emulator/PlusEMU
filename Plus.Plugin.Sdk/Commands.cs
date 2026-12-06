namespace Plus.Plugin;

/// <summary>Makes a class a chat command, such as <c>:level</c>.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class CommandAttribute(string name) : Attribute
{
    public string Name { get; } = name;
    public string Description { get; init; } = "";

    /// <summary>
    /// A key that the owner gives to ranks, such as <c>levels.use</c>. Empty lets every player use the command.
    /// A key named here is declared by that alone, so it needs no <see cref="PermissionKeyAttribute"/>.
    /// </summary>
    public string Permission { get; init; } = "";
}

/// <param name="Name">The command without the colon, such as <c>ha</c>.</param>
/// <param name="Usage">The words after the command as the hotel writes them, such as <c>%message%</c> or <c>&lt;amount&gt;</c>. Empty when the command takes no words.</param>
/// <param name="Description">The description as the hotel has it. It may be empty.</param>
public sealed record CommandInfo(string Name, string Usage, string Description);

public interface ICommand
{
    ValueTask ExecuteAsync(CommandContext context);
}

/// <summary>
/// A command with typed arguments. <typeparamref name="TArguments"/> is a record. Its constructor parameters are read from the
/// words after the command, in order. The usage text comes from their names.
/// </summary>
public interface ICommand<in TArguments> where TArguments : class
{
    ValueTask ExecuteAsync(CommandContext context, TArguments arguments);
}

/// <summary>Marks the last string parameter of a command's arguments. It takes the rest of the line.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class RestAttribute : Attribute;

public abstract class CommandContext
{
    public abstract IPlayer Player { get; }
    public abstract IReadOnlyList<string> Arguments { get; }
    public abstract CancellationToken Cancellation { get; }

    /// <summary>Whispers a text to the player who used the command.</summary>
    public abstract void Reply(string text);
}

/// <summary>
/// Makes a class an RCON command, so a website can talk to the plugin. The class implements <see cref="IRconCommand"/>.
/// </summary>
/// <param name="name">
/// Starts with the plugin id and a dot, for example <c>levels.top</c>. After that: lower-case letters, digits, <c>_</c> and <c>.</c>.
/// </param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class RconCommandAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

public interface IRconCommand
{
    /// <summary>
    /// Returns the text that the RCON client gets back, at most 32,000 characters. The command runs on the plugin's queue.
    /// The RCON client waits 5 seconds. When the command throws, the client only learns that it failed; the error is in the plugin log.
    /// </summary>
    /// <param name="arguments">At most 8 texts. A text has no colon and no line break.</param>
    ValueTask<string> ExecuteAsync(IReadOnlyList<string> arguments, CancellationToken cancellation);
}

/// <summary>Runs a class again and again, with this time between two runs.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ScheduleAttribute(string every) : Attribute
{
    /// <summary>The time between two runs, as <c>hh:mm:ss</c>.</summary>
    public string Every { get; } = every;
}

public interface IScheduledJob
{
    ValueTask RunAsync(CancellationToken cancellation);
}
