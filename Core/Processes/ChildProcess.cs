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

    internal static void Kill(Process process, bool tree = true)
    {
        try {
            if (!process.HasExited) {
                process.Kill(entireProcessTree: tree);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException or NotSupportedException) {
            // A process in the tree can exit during the walk.
            if (tree && e is not InvalidOperationException) {
                Kill(process, tree: false);
            }
        }
    }

    internal static (Process Process, Stream ToChild, Stream FromChild) Start(ProcessStartInfo start, IEnumerable<string> arguments, IEnumerable<string>? afterPipes = null)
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

            foreach (var argument in afterPipes ?? []) {
                start.ArgumentList.Add(argument);
            }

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
