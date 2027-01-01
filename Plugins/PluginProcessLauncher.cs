using System.Diagnostics;
using System.Net.Sockets;
using Plus.Core.Processes;
using Plus.Plugin.Protocol;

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
    public static PluginProcessLauncher ForThisProcess() => new(ChildProcess.Executable, ChildProcess.Arguments(PluginProcess.Switch));

    public IPluginChild Start(string group, int memoryLimitMb, PluginOptions options)
    {
        var start = new ProcessStartInfo(_executable)
        {
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["DOTNET_GCHeapHardLimit"] = ((long)(memoryLimitMb * HeapShareOfMemoryLimit) * 1024 * 1024).ToString("X");
        start.Environment["DOTNET_gcServer"] = "0";
        var lines = ListenForHooks();

        try {
            var (process, toChild, fromChild) = ChildProcess.Start(start, _leadingArguments, lines == null ? null : [lines.Path]);

            return new Child(process, toChild, fromChild, lines);
        }
        catch {
            lines?.Dispose();

            throw;
        }
    }

    private static HookLines? ListenForHooks()
    {
        try {
            return HookLines.Listen();
        }
        catch (Exception e) when (e is SocketException or IOException or UnauthorizedAccessException or NotSupportedException) {
            // Without lines the questions go with the other messages.
            return null;
        }
    }

    private sealed class Child : IPluginChild
    {
        private const int LongestOutputLine = 4096;

        private readonly Process _process;
        private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _disposeRequested;
        private int _disposed;

        public Child(Process process, Stream toChild, Stream fromChild, HookLines? hookLines)
        {
            _process = process;
            HookLines = hookLines;
            ToChild = toChild;
            FromChild = fromChild;
            ProcessId = process.Id;

            // A process that the plugin started can keep the pipes open after the plugin process is gone.
            // So the end of the process is watched too, not only the end of the pipes.
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) =>
            {
                _exited.TrySetResult();

                try {
                    Exited?.Invoke();
                }
                finally {
                    if (Volatile.Read(ref _disposeRequested) != 0) {
                        Release();
                    }
                }
            };
            _ = Forward(process.StandardOutput);
            _ = Forward(process.StandardError);
        }

        public event Action<string>? Output;

        public event Action? Exited;

        public Task WhenExited => _exited.Task;

        public HookLines? HookLines { get; }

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

            ChildProcess.Kill(_process);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposeRequested, 1) != 0) {
                return;
            }

            // Kill only requests termination. Keep the handle until the OS confirms the exit.
            Kill();
            HookLines?.Dispose();

            if (HasExited) {
                _exited.TrySetResult();
                Release();
            }
        }

        private void Release()
        {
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
