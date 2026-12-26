using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;

namespace Plus.Core.Processes;

internal static class ChildProcess
{
    internal static string Executable => Environment.ProcessPath ?? throw new InvalidOperationException("The path of the emulator executable is not known.");

    internal static string[] Arguments(string mode) =>
        Path.GetFileNameWithoutExtension(Executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? [Assembly.GetEntryAssembly()!.Location, mode]
            : [mode];

    internal static (Process Process, Stream ToChild, Stream FromChild) Start(ProcessStartInfo start, IEnumerable<string> arguments)
    {
        start.UseShellExecute = false;
        start.RedirectStandardInput = true;

        foreach (var argument in arguments) {
            start.ArgumentList.Add(argument);
        }

        var toChild = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        var fromChild = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);

        try {
            start.ArgumentList.Add(toChild.GetClientHandleAsString());
            start.ArgumentList.Add(fromChild.GetClientHandleAsString());
            var process = Process.Start(start) ?? throw new InvalidOperationException("The child process did not start.");
            toChild.DisposeLocalCopyOfClientHandle();
            fromChild.DisposeLocalCopyOfClientHandle();

            return (process, toChild, fromChild);
        }
        catch {
            toChild.Dispose();
            fromChild.Dispose();

            throw;
        }
    }
}
