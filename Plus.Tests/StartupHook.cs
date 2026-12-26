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

            if (File.Exists("fail-start")) {
                Environment.Exit(37);
            }

            new Thread(WaitForFault) { IsBackground = true }.Start();
        }
    }

    private static void WaitForFault()
    {
        var path = $"fault-{Environment.ProcessId}";

        while (!File.Exists(path)) {
            Thread.Sleep(20);
        }

        var fault = File.ReadAllText(path);

        if (fault is "host" or "term" or "twice" or "room") {
            Player(7).CustomBubbleId = 87;
            File.Delete(path);
        }

        switch (fault) {
            case "stack":
                Overflow();
                break;
            case "memory":
                GC.KeepAlive(new byte[128 * 1024 * 1024]);
                break;
            case "twice":
                lock (Player(7).WalletSync) {
                    new Thread(() => throw new InvalidOperationException("First crash")).Start();
                    SpinWait.SpinUntil(() => Plus.PlusEnvironment.Stopping);
                    new Thread(() => throw new InvalidOperationException("Second crash")).Start();
                    Thread.Sleep(500);
                }

                break;
            case "exception":
                throw new InvalidOperationException("Unhandled exception");
            case "failfast":
                Environment.FailFast("FailFast");
                break;
            case "pause":
                RunRoomPass(() =>
                {
                    File.Delete(path);

                    while (!File.Exists(path)) {
                        Thread.Sleep(10);
                    }
                });
                break;
            case "room":
            case "wallet":
                var visitor = Player(100);
                visitor.CustomBubbleId = 88;
                var items = visitor.CurrentRoom!.GetRoomItemHandler();
                var chair = items.GetItem(501)!;
                chair.Rotation = 2;
                items.UpdateItem(chair);

                if (fault == "wallet") {
                    lock (Player(7).WalletSync) {
                        new Thread(() => Plus.PlusEnvironment.ShutDownAfterCrash(null)).Start();
                        Thread.Sleep(Timeout.Infinite);
                    }
                }

                RunRoomPass(() => Thread.Sleep(Timeout.Infinite));
                break;
            case "hang":
                ThreadPool.SetMinThreads(1, 1);
                ThreadPool.SetMaxThreads(1, 1);
                ThreadPool.QueueUserWorkItem(_ => Thread.Sleep(Timeout.Infinite));
                break;
        }
    }

    private static Plus.HabboHotel.Users.Habbo Player(int id) => Plus.PlusEnvironment.GetHabboById(id)!;

    private static void RunRoomPass(Action pass)
    {
        var room = Player(7).CurrentRoom!;

        while (!Plus.HabboHotel.Rooms.RoomCycle.TryStart(room, () => room.RunFastPass(pass))) {
            Thread.Sleep(10);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Overflow() => 1 + Overflow();
}
