using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Dapper;
using MySqlConnector;
using Plus.Communication.Flash;
using Plus.Communication.Revisions;
using Plus.Tests.Plugins;
using Xunit;
using Xunit.Abstractions;
using static Plus.Communication.Packets.Incoming.ClientPacketHeader;
using static Plus.Communication.Packets.Outgoing.ServerPacketHeader;

namespace Plus.Tests;

[Collection("Foundation runtime database")]
public sealed class WorkerProcessTests(ITestOutputHelper output)
{
    [FoundationRuntimeDatabaseFact]
    public Task KilledWorkerLeavesNoPluginAndRepeatedCrashReturnsToHotel() => Recover("kill");

    [FoundationRuntimeDatabaseFact]
    public Task StackOverflowKeepsThePlayerInTheRoom() => Recover("stack");

    [FoundationRuntimeDatabaseFact]
    public Task OutOfMemoryKeepsThePlayerInTheRoom() => Recover("memory");

    [FoundationRuntimeDatabaseFact]
    public Task FailFastKeepsThePlayerInTheRoom() => Recover("failfast");

    [FoundationRuntimeDatabaseFact]
    public Task UnhandledExceptionPreservesTicketsAndRestarts() => Recover("exception");

    [FoundationRuntimeDatabaseFact]
    public Task StalledThreadPoolIsReplaced() => Recover("hang");

    [FoundationRuntimeDatabaseFact]
    public Task AStuckRoomStaysClosedInTheNewWorker() => Recover("room");

    [FoundationRuntimeDatabaseFact]
    public Task ALockedWalletDoesNotBlockOtherCrashSaves() => Recover("wallet");

    [FoundationRuntimeDatabaseFact]
    public Task FortyPlayersReturnToTheirOwnRoomsWhileANewPlayerLogsIn() => Recover("crowd");

    [FoundationRuntimeDatabaseFact]
    public Task FailedFirstStartReturnsTheWorkerExitCode() => Recover("start");

    [FoundationRuntimeDatabaseFact]
    public Task SigtermEndsTheStartupPrompt() => OperatingSystem.IsLinux() ? Recover("start", "-TERM") : Task.CompletedTask;

    [FoundationRuntimeDatabaseFact]
    public Task CtrlCEndsTheStartupPrompt() => OperatingSystem.IsLinux() ? Recover("start", "-INT") : Task.CompletedTask;

    [FoundationRuntimeDatabaseFact]
    public Task ASecondExceptionLetsTheCrashSaveFinish() => Recover("twice");

    [FoundationRuntimeDatabaseFact]
    public Task HostDeathSavesPlayersAndEndsTheWorker() => Recover("host");

    [FoundationRuntimeDatabaseFact]
    public Task SigtermSavesPlayersAndStopsTheHotel() => OperatingSystem.IsWindows() ? Task.CompletedTask : Recover("term");

    [FoundationRuntimeDatabaseFact]
    public Task PausingTheHotelKeepsTheSameWorker() => OperatingSystem.IsLinux() ? Recover("pause") : Task.CompletedTask;

    [FoundationRuntimeDatabaseFact]
    public Task AFailedRestartIsRetried() => OperatingSystem.IsLinux() ? Recover("retry") : Task.CompletedTask;

    private Task Recover(string fault, string? signal = null) => FoundationRuntimeDatabase.Run(async (_, connection) =>
    {
        RentalTestSupport.Migrate(connection);
        RentalTestSupport.Apply(connection, "225_LimitedRaffles.sql");
        FoundationRuntimeSmokeTests.Seed(connection);

        var saveRoom = fault is "room" or "wallet";

        if (fault == "crowd" || saveRoom) {
            connection.Execute("""
                INSERT INTO users (id, username, look, motto, account_created, last_online)
                    SELECT seq, CONCAT('visitor', seq), 'hd-180-1', '', UTC_TIMESTAMP(), UTC_TIMESTAMP() FROM seq_100_to_138;
                INSERT INTO user_statistics (id) SELECT seq FROM seq_100_to_138;
                INSERT INTO users_settings (user_id) SELECT seq FROM seq_100_to_138;
                INSERT INTO rooms (id, owner, model_name) SELECT seq, 7, 'model_a' FROM seq_100_to_103;
                """);
        }

        if (saveRoom) {
            connection.Execute("INSERT INTO items (id, user_id, room_id, base_item, x, y, extra_data) VALUES (501, 7, 100, 5, 1, 1, '')");
        }

        connection.Execute("""
            INSERT INTO users_settings (user_id) VALUES (8);
            INSERT INTO user_statistics (id) VALUES (8);
            INSERT INTO user_info (user_id) VALUES (8);
            UPDATE users SET auth_ticket = CONCAT('single-use-ticket-', id),
                auth_ticket_expires_at = DATE_ADD(UTC_TIMESTAMP(6), INTERVAL 300 SECOND);
            """);
        await using var folder = new PluginHarness();
        var root = folder.Root;
        var port = Configure(root, connection);
        var start = new ProcessStartInfo(PluginHarness.Executable)
        {
            WorkingDirectory = root,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            Environment = { ["DOTNET_STARTUP_HOOKS"] = typeof(StartupHook).Assembly.Location }
        };

        if (fault == "memory") {
            start.Environment["DOTNET_GCHeapHardLimit"] = (96 * 1024 * 1024).ToString("X");
        }

        if (fault == "start") {
            File.WriteAllText(Path.Join(root, "fail-start"), "");
        }

        if (signal != null) {
            start.Environment["SHELL"] = "/bin/sh";
            start.Environment["PLUS_HOST"] = start.FileName;
            start.FileName = "script";
            start.ArgumentList.Add("-qefc");
            start.ArgumentList.Add("echo $$ > host.pid; exec env --default-signal=INT \"$PLUS_HOST\"");
            start.ArgumentList.Add("console.log");
        }

        if (fault == "retry") {
            start.FileName += "-" + Guid.NewGuid().ToString("N");
            File.Copy(PluginHarness.Executable, start.FileName);
        }

        using var host = Process.Start(start)!;
        var stdout = host.StandardOutput.ReadToEndAsync();
        var stderr = host.StandardError.ReadToEndAsync();

        var visitors = Enumerable.Range(100, fault switch { "crowd" => 39, "room" or "wallet" => 1, _ => 0 })
            .Select(id => (Id: id, Room: 100 + id % 4, Socket: new TcpClient())).ToArray();

        try {
            if (signal != null) {
                var log = Path.Join(root, "console.log");
                await PluginHarness.Until(() => File.Exists(log) && File.ReadAllText(log).Contains("Press a key to exit"), "startup prompt");
                using var process = Child("host");
                await Signal(process, signal);
                await host.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(signal == "-INT" ? 130 : 143, host.ExitCode);

                return;
            }

            if (fault == "start") {
                await host.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
                Assert.Equal(37, host.ExitCode);

                return;
            }

            using var socket = new TcpClient();
            await PluginHarness.Until(() =>
            {
                try {
                    socket.Connect(IPAddress.Loopback, port);

                    return true;
                }
                catch (SocketException) {
                    return host.HasExited;
                }
            }, "game listener started", 60);
            Assert.False(host.HasExited);
            var client = new Player(socket.GetStream());
            await client.Send(ClientHelloEvent, new RevisionsCache().InternalRevision.Name, "HTML5", 2, 1);
            await client.Send(SSOTicketEvent, "single-use-ticket-7");
            await client.Receive(AuthenticationOkComposer);
            await client.EnterRoom();
            await Task.WhenAll(visitors.Select(async visitor =>
            {
                await visitor.Socket.ConnectAsync(IPAddress.Loopback, port);
                var player = new Player(visitor.Socket.GetStream());
                await player.Send(SSOTicketEvent, $"single-use-ticket-{visitor.Id}");
                await player.Receive(AuthenticationOkComposer);
                await player.EnterRoom(visitor.Room);
            }));
            Assert.True(File.Exists(Path.Join(root, "worker.pid")), "The hotel needs a separate game worker.");
            using var worker = Child("worker");
            using var plugin = Child("plugin");
            host.Refresh();
            output.WriteLine($"Host working set {host.WorkingSet64} bytes");

            var path = Path.Join(root, $"fault-{worker.Id}");

            if (fault == "retry") {
                File.Delete(start.FileName);
                worker.Kill();
                await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                await Task.Delay(TimeSpan.FromSeconds(2));
                File.Copy(PluginHarness.Executable, start.FileName);
            }
            else if (fault is "kill" or "crowd") {
                worker.Kill();
            }
            else {
                File.WriteAllText(Path.Join(root, "fault"), fault);
                File.Move(Path.Join(root, "fault"), path);

                if (fault is "host" or "term") {
                    await PluginHarness.Until(() => !File.Exists(path), "player change in memory");

                    if (fault == "host") {
                        host.Kill();
                    }
                    else {
                        await Signal(host, "-TERM");
                    }
                }
            }

            if (fault == "pause") {
                await PluginHarness.Until(() => !File.Exists(path), "room pass started");
                await Signal(host, "-STOP");

                try {
                    await Signal(worker, "-STOP");
                    await Task.Delay(TimeSpan.FromSeconds(46));
                }
                finally {
                    await Signal(worker, "-CONT");
                    await Signal(host, "-CONT");
                }

                await Task.Delay(TimeSpan.FromSeconds(2));
                File.WriteAllText(path, "");
                await Task.Delay(500);
                Assert.False(worker.HasExited);
                await client.Send(LatencyPingRequestEvent, 17);
                Assert.Equal(17, (await client.Receive(LatencyPingResponseComposer)).ReadInt());
                await Stop();

                return;
            }

            var exited = worker.WaitForExitAsync();

            if (fault is "hang" or "room") {
                Assert.NotSame(exited, await Task.WhenAny(exited, Task.Delay(TimeSpan.FromSeconds(30))));
            }

            await exited.WaitAsync(TimeSpan.FromSeconds(40));

            if (fault is "host" or "term" or "twice" or "room") {
                Assert.Equal(87, connection.QuerySingle<int>("SELECT bubble_id FROM users WHERE id=7"));
            }

            if (fault is "host" or "term") {
                await host.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                await plugin.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));

                if (fault == "term") {
                    Assert.Equal(0, host.ExitCode);
                    Assert.Equal(0, connection.QuerySingle<int>("SELECT COUNT(*) FROM users WHERE online OR auth_ticket <> ''"));
                }

                return;
            }

            var watch = Stopwatch.StartNew();
            using var newcomer = fault == "crowd" ? new TcpClient() : null;
            var returns = Task.CompletedTask;

            if (newcomer != null) {
                await newcomer.ConnectAsync(IPAddress.Loopback, port);
                var joining = new Player(newcomer.GetStream());
                await joining.Send(SSOTicketEvent, "single-use-ticket-8");
                returns = Task.WhenAll(visitors.Select(async visitor =>
                {
                    var player = new Player(visitor.Socket.GetStream());
                    Assert.Equal(visitor.Room, (await player.Receive(RoomForwardComposer)).ReadInt());
                    await player.EnterRoom(visitor.Room);
                }).Append(joining.Receive(AuthenticationOkComposer)));
            }

            if (saveRoom) {
                Assert.Equal(88, connection.QuerySingle<int>("SELECT bubble_id FROM users WHERE id=100"));
                Assert.Equal(2, connection.QuerySingle<int>("SELECT rot FROM items WHERE id=501"));
            }

            if (fault == "room") {
                await client.Receive(CloseConnectionComposer);
                await client.Send(OpenFlatConnectionEvent, 42, "");
                await client.Receive(CloseConnectionComposer);
            }
            else {
                var forward = await client.Receive(RoomForwardComposer);
                output.WriteLine($"Room forward after {watch.ElapsedMilliseconds} ms");
                Assert.Equal(42, forward.ReadInt());
                await client.EnterRoom();
                await returns;
                output.WriteLine($"Back in room after {watch.ElapsedMilliseconds} ms");
            }

            await plugin.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));

            if (fault == "crowd") {
                await PluginHarness.Until(() => connection.QuerySingle<int>("SELECT SUM(users_now) FROM rooms") == 40, "all players back in their rooms");
                Assert.Equal(41, connection.QuerySingle<int>("SELECT COUNT(*) FROM users WHERE online"));
            }
            else {
                Assert.Equal("single-use-ticket-8", connection.QuerySingle<string>("SELECT auth_ticket FROM users WHERE id=8"));
            }

            if (fault == "kill") {
                using var replacement = Child("worker");
                await host.StandardInput.WriteLineAsync("shutdown 5");
                await client.Receive(MaintenanceStatusComposer);
                replacement.Kill();
                await replacement.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                using var second = new TcpClient();
                await second.ConnectAsync(IPAddress.Loopback, port);
                var joining = new Player(second.GetStream());
                await joining.Send(SSOTicketEvent, "single-use-ticket-8");
                await client.Receive(CloseConnectionComposer);
                await client.Send(LatencyPingRequestEvent, 17);
                Assert.Equal(17, (await client.Receive(LatencyPingResponseComposer)).ReadInt());
                await joining.Receive(AuthenticationOkComposer);
                var availability = await joining.Receive(AvailabilityStatusComposer);
                Assert.True(availability.ReadBool());
                Assert.True(availability.ReadBool(), "The scheduled shutdown must survive the worker.");
                second.Close();
                await PluginHarness.Until(() => !connection.QuerySingle<bool>("SELECT online FROM users WHERE id=8"), "normal logout");
            }

            await Stop();

            async Task Stop()
            {
                var stopping = Stopwatch.StartNew();
                await host.StandardInput.WriteLineAsync("stop");
                await client.Receive(BroadcastMessageAlertComposer);
                await host.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Assert.True(stopping.Elapsed >= TimeSpan.FromSeconds(2.5), "Players need time to read the shutdown message.");
                Assert.Equal(0, host.ExitCode);
                Assert.Equal(0, connection.QuerySingle<int>("SELECT COUNT(*) FROM users WHERE online OR auth_ticket <> ''"));
            }
        }
        catch {
            if (!host.HasExited) {
                host.Kill(entireProcessTree: true);
                await host.WaitForExitAsync();
            }

            output.WriteLine(await stdout);
            output.WriteLine(await stderr);

            throw;
        }
        finally {
            if (fault == "retry") {
                File.Delete(start.FileName);
            }

            foreach (var visitor in visitors) {
                visitor.Socket.Dispose();
            }
        }

        Process Child(string name) => Process.GetProcessById(int.Parse(File.ReadAllText(Path.Join(root, name + ".pid"))));
    });

    private static async Task Signal(Process process, string signal)
    {
        using var kill = Process.Start("kill", [signal, process.Id.ToString()]);
        await kill.WaitForExitAsync();
        Assert.Equal(0, kill.ExitCode);
    }

    private static int Configure(string root, MySqlConnection connection)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var config = Directory.CreateDirectory(Path.Join(root, "Config")).FullName;
        var original = Path.Join(AppContext.BaseDirectory, "Config");
        File.Copy(Path.Join(original, "figuredata.xml"), Path.Join(config, "figuredata.xml"));
        File.Copy(Path.Join(original, "nlog.config"), Path.Join(config, "nlog.config"));
        var settings = JsonNode.Parse(File.ReadAllText(Path.Join(original, "config.json")))!;
        var database = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable("FOUNDATION_RUNTIME_DATABASE")!);
        settings["Database"]!["Name"] = connection.Database;
        settings["Database"]!["Port"] = database.Port;
        settings["Database"]!["Hostname"] = database.Server;
        settings["Database"]!["Username"] = database.UserID;
        settings["Database"]!["Password"] = database.Password;
        settings["Flash"]!["Port"] = port;
        settings["Flash"]!["MaxConnectionsPerIp"] = 41;
        settings["Nitro"]!["Port"] = 0;
        settings["Rcon"]!["Port"] = 0;
        settings["WebServer"]!["Port"] = 0;
        File.WriteAllText(Path.Join(config, "config.json"), settings.ToJsonString());
        var plugins = Directory.CreateDirectory(Path.Join(root, "plugins"));
        File.Copy(PluginHarness.TestPlugin("echo"), Path.Join(plugins.FullName, "echo.dll"));

        return port;
    }

    private sealed class Player(NetworkStream stream)
    {
        public async Task EnterRoom(int room = 42)
        {
            await Send(OpenFlatConnectionEvent, room, "");
            await Receive(RoomReadyComposer);
            await Send(GetRoomEntryDataEvent);
            Assert.Equal(room, (await Receive(RoomEntryInfoComposer)).ReadInt());
        }

        public async Task Send(uint header, params object[] fields)
        {
            var body = HabbiconTestSupport.Incoming(fields).Buffer;
            var bytes = new byte[6 + body.Length];
            FlashGameClient.EncodeInt32(bytes, bytes.Length - 4, 0);
            FlashGameClient.EncodeInt16(bytes, (short)header, 4);
            body.CopyTo(bytes.AsMemory(6));
            await stream.WriteAsync(bytes);
        }

        public async Task<FlashIncomingPacket> Receive(uint expected)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var length = new byte[4];

            while (true) {
                await stream.ReadExactlyAsync(length, timeout.Token);
                var frame = new byte[FlashGameClient.DecodeInt32(length)];
                await stream.ReadExactlyAsync(frame, timeout.Token);
                var header = FlashGameClient.DecodeInt16(frame);

                if (header == expected) {
                    return new FlashIncomingPacket { Buffer = frame.AsMemory(2) };
                }

                Assert.NotEqual((int)AuthenticationOkComposer, header);
                Assert.NotEqual((int)RoomForwardComposer, header);
            }
        }
    }
}
