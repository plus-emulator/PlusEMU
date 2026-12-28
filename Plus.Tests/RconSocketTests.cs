using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.Communication.RCON;
using Plus.Communication.RCON.Commands;
using Plus.HabboHotel.Users.Grants;
using Xunit;

namespace Plus.Tests;

/// <summary>Several programs talk to RCON at the same time, over a real socket.</summary>
public sealed class RconSocketTests
{
    private const string Status = "status";
    private const string Slow = "slow";
    private const string Here = "127.0.0.1";
    private const string OtherAddress = "127.0.0.2";
    private static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan HangGuard = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TenCallersAtOnceAllGetAnAnswerWhileALongCommandRuns(bool holdsItsThread)
    {
        const int callers = 10;
        const int rounds = 40;
        var hotel = new Hotel(holdsItsThread);
        var slow = hotel.Ask(Slow);
        await hotel.Entered(1);
        var failures = new List<string>();

        for (var round = 0; round < rounds; round++) {
            var answers = await Task.WhenAll(Enumerable.Range(0, callers).Select(_ => Task.Run(async () =>
            {
                try {
                    return await hotel.Ask(Status);
                }
                catch (Exception e) {
                    return e.Message;
                }
            })));
            failures.AddRange(answers.Where(answer => answer != "ok"));
        }

        Assert.Empty(failures);
        Assert.False(slow.IsCompleted);
        hotel.GoOn();
        Assert.Equal("ok", await slow);
    }

    [Fact]
    public async Task CallersThatSendNothingAreCutOffAndHoldUpNobodyForLong()
    {
        var hotel = new Hotel();
        var idle = new List<Socket>();

        for (var i = 0; i < RconSocket.Places + 10; i++) {
            idle.Add(await hotel.Connect());
        }

        var clock = Stopwatch.StartNew();
        Assert.Equal("ok", await hotel.Ask(Status));
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(15));

        foreach (var socket in idle) {
            Assert.Equal("RCON request timed out.", await Read(socket));
            socket.Dispose();
        }
    }

    [Fact]
    public async Task NoMoreCommandsRunAtOnceThanTheLimitAndTheNextOneWaitsForItsTurn()
    {
        var hotel = new Hotel();
        var asked = Enumerable.Range(0, RconSocket.Places + 1).Select(_ => hotel.Ask(Slow)).ToList();
        await hotel.Entered(RconSocket.Places);
        await Task.Delay(300);
        Assert.Equal(RconSocket.Places, hotel.Running);

        hotel.GoOn();

        Assert.All(await Task.WhenAll(asked), answer => Assert.Equal("ok", answer));
    }

    [Fact]
    public async Task ACallerFromAnotherAddressIsCutOffAndTakesNoPlace()
    {
        var hotel = new Hotel(allowed: OtherAddress);

        for (var i = 0; i < RconSocket.Places + 10; i++) {
            using var socket = await hotel.Connect();
            Assert.True(await IsCutOff(socket));
        }

        await hotel.AssertNobodyHasAPlace();
        Assert.Equal("ok", await hotel.Ask(Status, from: OtherAddress));
    }

    /// <summary>True when the hotel ended the connection. A hotel that does nothing fails the test.</summary>
    private static async Task<bool> IsCutOff(Socket socket)
    {
        try {
            return await socket.ReceiveAsync(new byte[1]).WaitAsync(HangGuard) == 0;
        }
        catch (SocketException) {
            return true;
        }
    }

    private static async Task<string?> Read(Socket socket)
    {
        using var reader = new StreamReader(new NetworkStream(socket), Encoding.UTF8);

        return await reader.ReadLineAsync().WaitAsync(HangGuard) is { } line ? JsonSerializer.Deserialize<JsonElement>(line).GetProperty("message").GetString() : null;
    }

    /// <summary>An RCON socket with one command that answers at once and one that waits.</summary>
    private sealed class Hotel : ICommandManager, IAcknowledgedRconCommand
    {
        private readonly TaskCompletionSource _go = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly bool _holdsItsThread;
        private readonly RconSocket _socket;
        private int _running;

        public Hotel(bool holdsItsThread = false, string allowed = Here)
        {
            _holdsItsThread = holdsItsThread;
            _socket = new RconSocket(this, NullLogger<RconSocket>.Instance, NullLogger<RconConnection>.Instance);
            _socket.Init(new() { Hostname = Here, Port = 0, AllowedAddresses = [allowed] });
        }

        public int Running => Volatile.Read(ref _running);

        public void GoOn() => _go.SetResult();

        public Task Entered(int commands) => Plugins.PluginHarness.Until(() => Running >= commands, $"{commands} commands run");

        /// <summary>Every place came back, and none came back twice. The socket itself has one place.</summary>
        public async Task AssertNobodyHasAPlace()
        {
            await Plugins.PluginHarness.Until(() => _socket.FreePlaces >= RconSocket.Places - 1, "every place is free");
            await Task.Delay(50);
            Assert.Equal(RconSocket.Places - 1, _socket.FreePlaces);
        }

        /// <summary>Connects with the time that Plus Manager gives a connection.</summary>
        public async Task<Socket> Connect(string from = Here)
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

            try {
                socket.Bind(new IPEndPoint(IPAddress.Parse(from), 0));
                await socket.ConnectAsync(_socket.EndPoint!).WaitAsync(ConnectLimit);
            }
            catch {
                socket.Dispose();

                throw;
            }

            return socket;
        }

        /// <summary>Asks one command and returns the message of the answer.</summary>
        public async Task<string?> Ask(string word, string from = Here)
        {
            using var socket = await Connect(from);
            await socket.SendAsync(Encoding.UTF8.GetBytes($"{{\"command\":\"plugins\",\"parameters\":[\"{word}\"]}}\n"));

            return await Read(socket);
        }

        public string Key => "plugins";
        string IRconCommand.Parameters => string.Empty;
        public string Description => string.Empty;
        public bool Parse(string data) => throw new InvalidOperationException("Acknowledged commands are not parsed.");
        public IAcknowledgedRconCommand Acknowledged(string command) => this;

        public async Task<GrantOutcome> Execute(string[] parameters)
        {
            if (parameters is [Slow]) {
                Interlocked.Increment(ref _running);

                if (_holdsItsThread) {
                    _go.Task.Wait();
                }

                await _go.Task;
                Interlocked.Decrement(ref _running);
            }

            return GrantOutcome.Success("done");
        }
    }
}
