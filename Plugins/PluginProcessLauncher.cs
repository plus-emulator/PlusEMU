using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using Plus.PluginHost;

namespace Plus.Plugins;

/// <summary>Starts a plugin process from an executable that understands <c>--plugin-host</c>.</summary>
internal sealed class PluginProcessLauncher : IPluginProcessLauncher
{
    // The rest of the memory limit is for the runtime itself and for code.
    private const double HeapShareOfMemoryLimit = 0.6;

    private readonly string _executable;
    private readonly IReadOnlyList<string> _leadingArguments;

    public PluginProcessLauncher(string executable, IReadOnlyList<string> leadingArguments)
    {
        _executable = executable;
        _leadingArguments = leadingArguments;
    }

    /// <summary>The launcher for a running emulator: it starts its own executable again.</summary>
    public static PluginProcessLauncher ForThisProcess()
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("The path of the emulator executable is not known.");
        var startedThroughDotnet = Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase);

        return startedThroughDotnet
            ? new(executable, [Assembly.GetEntryAssembly()!.Location, PluginHostProgram.Switch])
            : new(executable, [PluginHostProgram.Switch]);
    }

    public IPluginChild Start(string group, int memoryLimitMb, PluginOptions options)
    {
        var toChild = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        var fromChild = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);

        try {
            var start = new ProcessStartInfo(_executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            foreach (var argument in _leadingArguments) {
                start.ArgumentList.Add(argument);
            }

            start.ArgumentList.Add(toChild.GetClientHandleAsString());
            start.ArgumentList.Add(fromChild.GetClientHandleAsString());
            start.Environment["DOTNET_GCHeapHardLimit"] = ((long)(memoryLimitMb * HeapShareOfMemoryLimit) * 1024 * 1024).ToString("X");
            start.Environment["DOTNET_gcServer"] = "0";

            var process = Process.Start(start) ?? throw new InvalidOperationException("The plugin process did not start.");

            return new Child(process, toChild, fromChild);
        }
        catch {
            toChild.Dispose();
            fromChild.Dispose();

            throw;
        }
        finally {
            toChild.DisposeLocalCopyOfClientHandle();
            fromChild.DisposeLocalCopyOfClientHandle();
        }
    }

    private sealed class Child : IPluginChild
    {
        private const int LongestOutputLine = 4096;

        private readonly Process _process;
        private int _disposed;

        public Child(Process process, Stream toChild, Stream fromChild)
        {
            _process = process;
            ToChild = toChild;
            FromChild = fromChild;
            ProcessId = process.Id;

            // A process that the plugin started can keep the pipes open after the plugin process is gone.
            // So the end of the process is watched too, not only the end of the pipes.
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => Exited?.Invoke();
            _ = Forward(process.StandardOutput);
            _ = Forward(process.StandardError);
        }

        public event Action<string>? Output;

        public event Action? Exited;

        public Stream FromChild { get; }
        public Stream ToChild { get; }
        public int ProcessId { get; }

        public bool HasExited
        {
            get
            {
                if (Volatile.Read(ref _disposed) != 0) {
                    return true;
                }

                try {
                    return _process.HasExited;
                }
                catch (InvalidOperationException) {
                    return true;
                }
            }
        }

        public long MemoryBytes
        {
            get
            {
                if (Volatile.Read(ref _disposed) != 0) {
                    return 0;
                }

                try {
                    _process.Refresh();

                    return _process.HasExited ? 0 : _process.WorkingSet64;
                }
                catch (InvalidOperationException) {
                    return 0;
                }
            }
        }

        public void Kill()
        {
            if (Volatile.Read(ref _disposed) != 0) {
                return;
            }

            try {
                if (!_process.HasExited) {
                    _process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException or NotSupportedException) {
            }
        }

        public void Dispose()
        {
            Kill();

            if (Interlocked.Exchange(ref _disposed, 1) == 0) {
                _process.Dispose();
            }
        }

        /// <summary>Passes console output on line by line. A line without an end is cut, so it cannot fill the memory.</summary>
        private async Task Forward(StreamReader reader)
        {
            var buffer = new char[LongestOutputLine];
            var line = new System.Text.StringBuilder();

            try {
                int read;

                while ((read = await reader.ReadAsync(buffer)) > 0) {
                    foreach (var character in buffer.AsSpan(0, read)) {
                        if (character == '\n' || line.Length >= LongestOutputLine) {
                            Emit(line);
                        }

                        if (character is not ('\n' or '\r')) {
                            line.Append(character);
                        }
                    }
                }

                Emit(line);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) {
            }
        }

        private void Emit(System.Text.StringBuilder line)
        {
            if (line.Length > 0) {
                Output?.Invoke(line.ToString());
                line.Clear();
            }
        }
    }
}
