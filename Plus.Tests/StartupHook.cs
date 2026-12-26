using System.Runtime.CompilerServices;

// DOTNET_STARTUP_HOOKS requires this name in the global namespace.
internal static class StartupHook
{
    public static void Initialize()
    {
        if (Environment.GetCommandLineArgs().Contains("--plugin-host")) {
            File.WriteAllText("plugin.pid", Environment.ProcessId.ToString());
        }

        if (Environment.GetCommandLineArgs().Contains("--worker")) {
            File.WriteAllText("worker.pid", Environment.ProcessId.ToString());
            new Thread(WaitForFault) { IsBackground = true }.Start();
        }
    }

    private static void WaitForFault()
    {
        var path = $"fault-{Environment.ProcessId}";

        while (!File.Exists(path)) {
            Thread.Sleep(20);
        }

        switch (File.ReadAllText(path)) {
            case "stack":
                Overflow();
                break;
            case "memory":
                GC.KeepAlive(new byte[128 * 1024 * 1024]);
                break;
            case "exception":
                throw new InvalidOperationException("Unhandled exception");
            case "failfast":
                Environment.FailFast("FailFast");
                break;
            case "room":
                HoldRoomPass();
                break;
            case "hang":
                ThreadPool.SetMinThreads(1, 1);
                ThreadPool.SetMaxThreads(1, 1);
                ThreadPool.QueueUserWorkItem(_ => Thread.Sleep(Timeout.Infinite));
                break;
        }
    }

    private static void HoldRoomPass()
    {
        var room = Plus.PlusEnvironment.GetHabboById(7)!.CurrentRoom!;

        while (!Plus.HabboHotel.Rooms.RoomCycle.TryStart(room, () => Thread.Sleep(Timeout.Infinite))) {
            Thread.Sleep(10);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Overflow() => 1 + Overflow();
}
