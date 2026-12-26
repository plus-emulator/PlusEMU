using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Plus.Communication.Flash;
using Plus.Communication.Nitro;
using Plus.Core;
using Plus.Core.Processes;
using Plus.Plugin.Protocol;

namespace Plus.Communication.Worker;

internal sealed class WorkerSupervisor(GameGateway gateway, IFlashServer flash, INitroServer nitro, ILogger<WorkerSupervisor> logger)
{
    private static readonly TimeSpan CrashWindow = TimeSpan.FromMinutes(10);
    internal static readonly TimeSpan HealthTimeout = TimeSpan.FromSeconds(15);
    private WorkerStart _start = new(false, []);
    private readonly TaskCompletionSource _stop = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile FrameConnection? _pipe;

    internal async Task<int> Run(string[] arguments)
    {
        using var term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
        var console = new Thread(ReadConsole) { IsBackground = true, Name = "Console" };
        var restart = new RestartDelay();
        long? lastCrash = null;
        var hotelView = false;

        try {
            if (!flash.Start() || !nitro.Start()) {
                return 1;
            }

            while (!_stop.Task.IsCompleted) {
                foreach (var (id, until) in _start.BlockedRooms) {
                    if (until <= DateTimeOffset.UtcNow) {
                        _start.BlockedRooms.Remove(id);
                    }
                }

                (Process Process, Stream ToChild, Stream FromChild) launched;

                try {
                    launched = ChildProcess.Start(new(ChildProcess.Executable),
                        [.. ChildProcess.Arguments("--worker"), JsonSerializer.Serialize(_start), .. arguments]);
                }
                catch (Exception error) when (_start.Restarting) {
                    var retry = restart.Take();
                    logger.LogError(error, "Could not start worker. Retrying in {Delay}", retry);
                    await Task.WhenAny(Task.Delay(retry), _stop.Task);
                    continue;
                }

                using var child = launched.Process;
                using var pipe = GameMessage.Connect(launched.FromChild, launched.ToChild);
                var worker = new Worker(pipe, gateway, hotelView, logger, _stop, _start, console);
                _pipe = pipe;
                pipe.Start(worker);
                await Watch(child, worker);
                _pipe = null;

                if (_stop.Task.IsCompleted || child.ExitCode == 0) {
                    return 0;
                }

                if (!_start.Restarting && worker.ReadyAt == 0) {
                    term.Dispose();
                    interrupt.Dispose();
                    ConsoleWindow.WaitForKey();

                    return child.ExitCode;
                }

                _start = _start with { Restarting = true };
                var now = Stopwatch.GetTimestamp();
                hotelView = lastCrash.HasValue && Stopwatch.GetElapsedTime(lastCrash.Value, now) < CrashWindow;
                var stable = worker.ReadyAt != 0 && Stopwatch.GetElapsedTime(worker.ReadyAt, now) >= RestartDelay.StableAfter;
                var delay = lastCrash == null || stable ? TimeSpan.Zero : restart.Take();

                if (stable) {
                    restart = new();
                }

                lastCrash = now;
                logger.LogWarning("Worker {Pid} exited with code {Code}. Restarting in {Delay}", child.Id, child.ExitCode, delay);
                await Task.WhenAny(Task.Delay(delay), _stop.Task);
            }

            return 0;
        }
        finally {
            flash.Stop();
            nitro.Stop();
        }
    }

    internal static bool MissedCheck(TimeSpan elapsed, bool hostDebugging, bool workerDebugging) =>
        !hostDebugging && !workerDebugging && elapsed > HealthTimeout;

    private async Task Watch(Process child, Worker worker)
    {
        var exited = child.WaitForExitAsync();
        var lastPoll = Stopwatch.GetTimestamp();

        while (!exited.IsCompleted) {
            if (_stop.Task.IsCompleted) {
                _pipe!.Send(new GameMessage(Operation.Stop));
                await Task.WhenAny(exited, Task.Delay(TimeSpan.FromSeconds(30)));

                break;
            }

            if (worker.Stuck.Task.IsCompleted) {
                await Task.WhenAny(exited, Task.Delay(TimeSpan.FromSeconds(10)));

                break;
            }

            if (worker.Closed.Task.IsCompleted) {
                await Task.WhenAny(exited, Task.Delay(1000));

                break;
            }

            if (Volatile.Read(ref worker.ReadyAt) != 0) {
                var now = Stopwatch.GetTimestamp();
                var asked = Interlocked.CompareExchange(ref worker.AskedAt, now, 0);

                // After a host pause, give the worker a poll to answer an in-flight check.
                if (asked != 0 && Stopwatch.GetElapsedTime(lastPoll, now) < HealthTimeout
                    && MissedCheck(Stopwatch.GetElapsedTime(asked, now), Debugger.IsAttached, worker.Debugging)) {
                    logger.LogError("Worker {Pid} missed its health check", child.Id);

                    break;
                }

                lastPoll = now;
                _pipe!.Send(new GameMessage(Operation.CheckHealth, Number: Debugger.IsAttached ? 1u : 0));
            }

            await Task.WhenAny(exited, _stop.Task, worker.Closed.Task, worker.Stuck.Task, Task.Delay(1000));
        }

        ChildProcess.Kill(child);

        await exited;
        await Task.WhenAny(worker.Closed.Task, Task.Delay(1000));
    }

    private void Stop(PosixSignalContext context)
    {
        context.Cancel = true;
        _stop.TrySetResult();
    }

    private void ReadConsole()
    {
        try {
            while (true) {
                if (!Console.IsInputRedirected) {
                    if (Console.ReadKey(true).Key != ConsoleKey.Enter) {
                        continue;
                    }

                    Console.Write("plus> ");
                }

                if (Console.ReadLine() is not { } line) {
                    return;
                }

                _pipe?.Send(new GameMessage(Operation.ConsoleLine, Data: Encoding.UTF8.GetBytes(line)));
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException) {
            logger.LogWarning(e, "Console input stopped");
        }
    }

    private sealed class Worker(FrameConnection pipe, GameGateway gateway, bool hotelView, ILogger logger, TaskCompletionSource stop,
        WorkerStart start, Thread console) : IFrameHandler
    {
        internal readonly TaskCompletionSource Closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal volatile bool Debugging;
        internal long ReadyAt;
        internal long AskedAt;
        internal readonly TaskCompletionSource Stuck = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void OnClosed(Exception? error)
        {
            if (error != null) {
                logger.LogError(error, "Worker channel closed");
            }

            gateway.Unavailable(pipe);
            Closed.TrySetResult();
        }

        public void OnFrame(MessageKind kind, ReadOnlySpan<byte> body)
        {
            var message = WireCodec.Decode<GameMessage>(body);

            switch (message.Kind) {
                case Operation.Ready:
                    Debugging = message.Number != 0;
                    Volatile.Write(ref ReadyAt, Stopwatch.GetTimestamp());
                    gateway.Ready(pipe, hotelView);

                    if (!start.Restarting) {
                        console.Start();
                    }

                    break;
                case Operation.Healthy:
                    Debugging = message.Number != 0;
                    Volatile.Write(ref AskedAt, 0);
                    break;
                case Operation.StuckRoom:
                    start.BlockedRooms[message.Number] = DateTimeOffset.UtcNow + CrashWindow;
                    logger.LogError("Room {Id} ran for over 15 seconds. Closing it for 10 minutes", message.Number);
                    Stuck.TrySetResult();
                    break;
                case Operation.Schedule:
                    start.Pending = JsonSerializer.Deserialize<ShutdownPlan>(message.Data.Span);
                    break;
                case Operation.Stop:
                    stop.TrySetResult();
                    break;
                default:
                    gateway.Deliver(message);
                    break;
            }
        }
    }
}
