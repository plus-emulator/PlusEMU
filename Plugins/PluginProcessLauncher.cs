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

    public IPluginChild Start(string group, PluginOptions options)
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
            start.Environment["DOTNET_GCHeapHardLimit"] = ((long)(options.MemoryLimitMb * HeapShareOfMemoryLimit) * 1024 * 1024).ToString("X");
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
        private readonly Process _process;
        private int _disposed;

        public Child(Process process, Stream toChild, Stream fromChild)
        {
            _process = process;
            ToChild = toChild;
            FromChild = fromChild;
            ProcessId = process.Id;
            process.OutputDataReceived += (_, e) => Forward(e.Data);
            process.ErrorDataReceived += (_, e) => Forward(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }

        public event Action<string>? Output;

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

        private void Forward(string? line)
        {
            if (!string.IsNullOrEmpty(line)) {
                Output?.Invoke(line);
            }
        }
    }
}
