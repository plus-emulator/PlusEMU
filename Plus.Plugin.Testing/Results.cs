namespace Plus.Plugin.Testing;

public enum ChatOutcome
{
    /// <summary>The room sees the line.</summary>
    Shown,

    /// <summary>A hook stopped the line, or a hook left it empty.</summary>
    Stopped,

    /// <summary>The line was a command of the plugin, and the command ran.</summary>
    Command,
}

/// <param name="Text">The text that the room sees, after the hooks changed it.</param>
/// <param name="Reason">The reason that a hook gave when it stopped the line. The player also gets it as a whisper.</param>
public sealed record ChatResult(ChatOutcome Outcome, string Text, string Reason);

/// <param name="Allowed">False when a hook stopped the action.</param>
/// <param name="Reason">The reason that a hook gave when it stopped the action. The player also gets it, as a whisper or as an alert.</param>
public sealed record HookResult(bool Allowed, string Reason);

/// <param name="Ok">False when the command failed. The RCON client then gets no text.</param>
public sealed record RconResult(bool Ok, string Text);

public enum PluginLogLevel
{
    Debug,
    Info,
    Warning,
    Error,
}

public sealed record LogLine(PluginLogLevel Level, string Message);

/// <summary>Plugin code that threw. The emulator counts it as a failed handler and shows it in <c>plugins info</c>.</summary>
/// <param name="What">What failed, such as <c>command level</c> or <c>event PlayerChatted in XpOnChat</c>.</param>
public sealed record Failure(string What, Exception Exception);

public sealed record Bubble(string Text, string Image);

/// <param name="Kind"><c>kick</c>, <c>mute</c> or <c>ban</c>.</param>
public sealed record Sanction(string Kind, TimeSpan Duration, string Reason);

public sealed record Effect(int EffectId, TimeSpan Duration);
