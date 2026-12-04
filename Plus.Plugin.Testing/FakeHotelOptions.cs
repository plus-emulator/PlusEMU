namespace Plus.Plugin.Testing;

public sealed class FakeHotelOptions
{
    /// <summary>The plugin id. Without it the fake reads the id from the <c>plugin.json</c> that the build put in the plugin's DLL.</summary>
    public string? PluginId { get; set; }

    /// <summary>The classes of the plugin that take part. Without it every class in the plugin's DLL takes part, as in the emulator.</summary>
    public IReadOnlyCollection<Type>? Classes { get; set; }

    /// <summary>Values that the owner set before the start, by name, such as <c>xp_per_chat</c>.</summary>
    public Dictionary<string, string> Settings { get; } = new(StringComparer.Ordinal);

    /// <summary>Texts that the owner set before the start, by name, such as <c>level_up</c>.</summary>
    public Dictionary<string, string> Texts { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// When true, the fake throws the error of plugin code that failed, at the end of the step that ran it.
    /// When false, it only adds the error to <see cref="FakeHotel.Failures"/> and goes on, as the emulator does.
    /// </summary>
    public bool ThrowFailures { get; set; } = true;

    /// <summary>The time that <see cref="TimeProvider"/> gives the plugin at the start. <see cref="FakeHotel.AdvanceAsync"/> moves it.</summary>
    public DateTimeOffset StartsAt { get; set; } = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
}
