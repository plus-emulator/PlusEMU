using System.IO.Pipes;

namespace Plus.PluginHost;

/// <summary>The entry point of a plugin process.</summary>
public static class PluginHostProgram
{
    public const string Switch = Plugin.Protocol.PluginProcess.Switch;

    /// <summary>
    /// Runs until the emulator asks to stop or the connection ends. Returns the exit code.
    /// The first two arguments are the pipe handles that the emulator made for this process: the one to read from, then the one to write to.
    /// A third argument is the place where this process connects its lines for questions.
    /// </summary>
    public static int Run(string[] arguments)
    {
        if (arguments.Length is not (2 or 3)) {
            Console.Error.WriteLine($"{Switch} is started by the emulator and needs two pipe handles.");

            return 2;
        }

        using var input = new AnonymousPipeClientStream(PipeDirection.In, arguments[0]);
        using var output = new AnonymousPipeClientStream(PipeDirection.Out, arguments[1]);

        return new Host(input, output, arguments.Length == 3 ? arguments[2] : null).Run();
    }
}
