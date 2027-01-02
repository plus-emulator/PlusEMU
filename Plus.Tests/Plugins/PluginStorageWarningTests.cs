using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Plus.Plugins;
using Plus.Plugins.Storage;
using Xunit;

namespace Plus.Tests.Plugins;

/// <summary>How often plugin storage logs a failure. A server on a local port refuses every connection with an error that the test picks.</summary>
public sealed class PluginStorageWarningTests : IAsyncLifetime
{
    // MariaDB ends a statement that runs too long with this error.
    private const int StatementTooLong = 1969;
    private const int TooManyConnections = 1040;

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly MalformedPacketTests.RecordingLogger<PluginStorage> _logger = new(LogLevel.Warning);
    private readonly RefusingDatabase _database = new();
    private readonly PluginStorage _storage;

    public PluginStorageWarningTests() => _storage = new PluginStorage(_database.ConnectionString, new PluginOptions(), _logger, _clock);

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _database.StopAsync();

    private IReadOnlyList<string> Warnings => _logger.Entries.Select(entry => entry.Message).ToList();

    private async Task ReadFailsAsync(string plugin, string reason = "The storage could not read the last saved event.") =>
        Assert.Equal(reason, (await Assert.ThrowsAsync<PluginStorageException>(() => _storage.LastEventAsync(plugin))).Message);

    private async Task BeginFailsAsync(string plugin) =>
        Assert.Equal("The storage could not open a transaction.", (await Assert.ThrowsAsync<PluginStorageException>(() => _storage.BeginAsync(plugin))).Message);

    [Fact]
    public async Task TheSameFailureIsLoggedOnceIn60SecondsAndThePluginGetsEveryError()
    {
        await ReadFailsAsync("shop");
        await ReadFailsAsync("shop");
        _clock.Advance(TimeSpan.FromSeconds(59));
        await ReadFailsAsync("shop");

        Assert.Equal(["Plugin shop storage could not read the last saved event"], Warnings);

        _clock.Advance(TimeSpan.FromSeconds(2));
        await ReadFailsAsync("shop");
        await ReadFailsAsync("shop");

        Assert.Equal(2, Warnings.Count);
    }

    [Fact]
    public async Task AnotherPluginIsLoggedAtOnce()
    {
        await ReadFailsAsync("shop");
        await ReadFailsAsync("game");
        await ReadFailsAsync("shop");
        await ReadFailsAsync("game");

        Assert.Equal(["Plugin shop storage could not read the last saved event", "Plugin game storage could not read the last saved event"], Warnings);
    }

    [Fact]
    public async Task AnotherActionIsLoggedAtOnce()
    {
        await ReadFailsAsync("shop");
        await BeginFailsAsync("shop");
        await ReadFailsAsync("shop");
        await BeginFailsAsync("shop");

        Assert.Equal(["Plugin shop storage could not read the last saved event", "Plugin shop storage could not open a transaction"], Warnings);
    }

    [Fact]
    public async Task AnotherKindOfErrorIsLoggedAtOnce()
    {
        const string tookTooLong = "The storage could not read the last saved event. The query took too long and was stopped.";

        await ReadFailsAsync("shop");
        _database.Error = StatementTooLong;
        await ReadFailsAsync("shop", tookTooLong);
        await ReadFailsAsync("shop", tookTooLong);
        _database.Error = TooManyConnections;
        await ReadFailsAsync("shop");

        Assert.Equal(2, Warnings.Count);
    }

    [Fact]
    public async Task EachFailureHasItsOwn60Seconds()
    {
        await ReadFailsAsync("shop");
        _clock.Advance(TimeSpan.FromSeconds(30));
        await ReadFailsAsync("game");
        _clock.Advance(TimeSpan.FromSeconds(31));
        await ReadFailsAsync("shop");
        await ReadFailsAsync("game");

        Assert.Equal(3, Warnings.Count);

        _clock.Advance(TimeSpan.FromSeconds(30));
        await ReadFailsAsync("shop");
        await ReadFailsAsync("game");

        Assert.Equal(4, Warnings.Count);
        Assert.Contains("game", Warnings[^1]);
    }

    [Fact]
    public async Task TheSameFailureAtTheSameTimeIsLoggedOnce()
    {
        await Task.WhenAll(Enumerable.Range(0, 24).Select(_ => Task.Run(() => ReadFailsAsync("shop"))));

        Assert.Single(Warnings);
    }

    /// <summary>A database server that answers every new connection with an error and closes it.</summary>
    private sealed class RefusingDatabase
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _serving;
        private volatile int _error = TooManyConnections;

        public RefusingDatabase()
        {
            _listener.Start();
            _serving = ServeAsync();
        }

        public int Error
        {
            set => _error = value;
        }

        public string ConnectionString =>
            $"Server=127.0.0.1;Port={((IPEndPoint)_listener.LocalEndpoint).Port};User ID=test;Password=test;Database=test;SslMode=None;ConnectionTimeout=30";

        public async Task StopAsync()
        {
            await _stop.CancelAsync();
            await _serving;
            _listener.Stop();
        }

        private async Task ServeAsync()
        {
            try {
                while (true) {
                    _ = RefuseAsync(await _listener.AcceptTcpClientAsync(_stop.Token), _error);
                }
            }
            catch (OperationCanceledException) {
                // The test is over.
            }
        }

        private static async Task RefuseAsync(TcpClient client, int error)
        {
            using (client) {
                // An error packet where the greeting of the server belongs.
                byte[] payload = [0xff, (byte)error, (byte)(error >> 8), .. "The server refuses."u8];
                var stream = client.GetStream();

                try {
                    await stream.WriteAsync((byte[])[(byte)payload.Length, 0, 0, 0, .. payload]);

                    // The client closes first, so that it gets the whole packet.
                    await stream.ReadAsync(new byte[1]);
                }
                catch (IOException) {
                    // The client closed the connection.
                }
            }
        }
    }
}
