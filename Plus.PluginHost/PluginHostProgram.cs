namespace Plus.PluginHost;

/// <summary>The entry point of a plugin process.</summary>
public static class PluginHostProgram
{
    public const string Switch = "--plugin-host";

    /// <summary>Runs until the emulator asks to stop or the connection ends. Returns the exit code.</summary>
    public static int Run(string[] arguments) => throw new NotImplementedException();
}
