using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Plus.Communication.Abstractions;
using Plus.Communication.Nitro;
using Xunit;
using static Plus.Tests.NitroTestSupport;

namespace Plus.Tests;

public sealed class ConnectionAdmissionTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly IPAddress Visitor = IPAddress.Parse("203.0.113.7");

    [Fact]
    public void TrustedProxyForwardsTheRealIp()
    {
        var address = Admission().Resolve(IPAddress.Loopback, [("X-Real-IP", "203.0.113.7")]);

        Assert.Equal(new ClientAddress(Visitor, true), address);
    }

    [Fact]
    public void ForgedForwardedForEntriesAreIgnoredForTheLastOne()
    {
        var address = Admission().Resolve(IPAddress.Loopback, [("X-Forwarded-For", "6.6.6.6, 10.0.0.9, 203.0.113.7")]);

        Assert.Equal(new ClientAddress(Visitor, true), address);
    }

    [Fact]
    public void TheLastForwardedForLineWins()
    {
        var address = Admission().Resolve(IPAddress.Loopback, [("X-Forwarded-For", "6.6.6.6"), ("X-Forwarded-For", "203.0.113.7")]);

        Assert.Equal(new ClientAddress(Visitor, true), address);
    }

    [Fact]
    public void RealIpWinsOverForwardedFor()
    {
        var address = Admission().Resolve(IPAddress.Loopback, [("X-Forwarded-For", "198.51.100.4"), ("X-Real-IP", "203.0.113.7")]);

        Assert.Equal(new ClientAddress(Visitor, true), address);
    }

    [Fact]
    public void HeaderNamesIgnoreCase()
    {
        Assert.Equal(new ClientAddress(Visitor, true), Admission().Resolve(IPAddress.Loopback, [("x-real-ip", "203.0.113.7")]));
        Assert.Equal(new ClientAddress(Visitor, true), Admission().Resolve(IPAddress.Loopback, [("x-forwarded-for", "203.0.113.7")]));
    }

    [Fact]
    public void AnUntrustedPeerKeepsItsSocketAddress()
    {
        var peer = IPAddress.Parse("198.51.100.20");

        var address = Admission().Resolve(peer, [("X-Real-IP", "203.0.113.7"), ("X-Forwarded-For", "203.0.113.7")]);

        Assert.Equal(new ClientAddress(peer, true), address);
    }

    [Fact]
    public void IPv6LoopbackIsATrustedProxy()
    {
        Assert.Equal(new ClientAddress(IPAddress.Parse("2001:db8::5"), true), Admission().Resolve(IPAddress.IPv6Loopback, [("X-Real-IP", "2001:db8::5")]));
        Assert.Equal(new ClientAddress(Visitor, true), Admission().Resolve(IPAddress.IPv6Loopback, [("X-Forwarded-For", "203.0.113.7")]));
    }

    [Fact]
    public void AnIPv4MappedLoopbackPeerIsTrustedAndMappedVisitorsAreUnwrapped()
    {
        var address = Admission().Resolve(IPAddress.Parse("::ffff:127.0.0.1"), [("X-Real-IP", "::ffff:203.0.113.7")]);

        Assert.Equal(new ClientAddress(Visitor, true), address);
    }

    [Theory]
    [InlineData("203.0.113.7:51234")]
    [InlineData(" 203.0.113.7 ")]
    public void AForwardedIPv4AddressMayCarryAPortOrSpaces(string value)
    {
        Assert.Equal(new ClientAddress(Visitor, true), Admission().Resolve(IPAddress.Loopback, [("X-Forwarded-For", value)]));
    }

    [Fact]
    public void AForwardedIPv6AddressMayCarryAPort()
    {
        Assert.Equal(new ClientAddress(IPAddress.Parse("2001:db8::5"), true), Admission().Resolve(IPAddress.Loopback, [("X-Forwarded-For", "[2001:db8::5]:443")]));
    }

    [Theory]
    [InlineData("X-Real-IP", "")]
    [InlineData("X-Real-IP", "unknown")]
    [InlineData("X-Real-IP", "1234")]
    [InlineData("X-Real-IP", "999.1.1.1")]
    [InlineData("X-Forwarded-For", "203.0.113.7, not-an-address")]
    [InlineData("X-Forwarded-For", "203.0.113.7,")]
    [InlineData("X-Forwarded-For", "")]
    public void ABadHeaderFallsBackToTheSocketAddress(string name, string value)
    {
        var address = Admission().Resolve(IPAddress.Loopback, [(name, value)]);

        Assert.Equal(new ClientAddress(IPAddress.Loopback, false), address);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    public void AForwardedLoopbackOrUnspecifiedAddressIsNoVisitor(string value)
    {
        Assert.Equal(new ClientAddress(IPAddress.Loopback, false), Admission().Resolve(IPAddress.Loopback, [("X-Real-IP", value)]));
        Assert.Equal(new ClientAddress(IPAddress.Loopback, false), Admission().Resolve(IPAddress.Loopback, [("X-Forwarded-For", value)]));
    }

    [Fact]
    public void IPv6ScopeIdsShareOneAddress()
    {
        var admission = Admission(Limit(1));
        var first = admission.Resolve(IPAddress.Loopback, [("X-Real-IP", "2001:db8::1%1")]);
        var second = admission.Resolve(IPAddress.Loopback, [("X-Real-IP", "2001:db8::1%2")]);

        Assert.Equal(new ClientAddress(IPAddress.Parse("2001:db8::1"), true), first);
        Assert.NotNull(admission.TryAdmit(first));
        Assert.Null(admission.TryAdmit(second));
    }

    [Fact]
    public void ABadRealIpFallsBackToForwardedFor()
    {
        var address = Admission().Resolve(IPAddress.Loopback, [("X-Real-IP", "unknown"), ("X-Forwarded-For", "203.0.113.7")]);

        Assert.Equal(new ClientAddress(Visitor, true), address);
    }

    [Fact]
    public void ATrustedProxyWithoutHeadersIsNoVisitor()
    {
        Assert.Equal(new ClientAddress(IPAddress.Loopback, false), Admission().Resolve(IPAddress.Loopback, [("Host", "127.0.0.1")]));
    }

    [Fact]
    public void ConfiguredTrustedProxiesReplaceTheLoopbackDefault()
    {
        var admission = Admission(new NitroServerConfiguration { TrustedProxies = ["10.0.0.2", "not-an-address"] });

        Assert.Equal(new ClientAddress(Visitor, true), admission.Resolve(IPAddress.Parse("10.0.0.2"), [("X-Real-IP", "203.0.113.7")]));
        Assert.Equal(new ClientAddress(IPAddress.Loopback, true), admission.Resolve(IPAddress.Loopback, [("X-Real-IP", "203.0.113.7")]));
    }

    [Fact]
    public void NitroDefaultsKeepLoopbackTrustAndTwentyConnections()
    {
        var nitro = Bind(new() { ["Nitro:Port"] = "2096" });

        Assert.Null(nitro.TrustedProxies);
        Assert.Equal(20, nitro.MaxConnectionsPerIp);
        Assert.Equal(new ClientAddress(Visitor, true), Admission(nitro).Resolve(IPAddress.Loopback, [("X-Real-IP", "203.0.113.7")]));
    }

    [Fact]
    public void NitroBindsTrustedProxiesAndTheConnectionLimit()
    {
        var nitro = Bind(new()
        {
            ["Nitro:TrustedProxies:0"] = "10.0.0.2",
            ["Nitro:MaxConnectionsPerIp"] = "5"
        });

        Assert.Equal(["10.0.0.2"], nitro.TrustedProxies!);
        Assert.Equal(5, nitro.MaxConnectionsPerIp);
    }

    [Fact]
    public void AnAddressGetsOnlyItsLimitOfConnections()
    {
        var admission = Admission(Limit(2));
        var visitor = new ClientAddress(Visitor, true);

        Assert.NotNull(admission.TryAdmit(visitor));
        Assert.NotNull(admission.TryAdmit(visitor));
        Assert.Null(admission.TryAdmit(visitor));
        Assert.NotNull(admission.TryAdmit(new ClientAddress(IPAddress.Parse("203.0.113.8"), true)));
    }

    [Fact]
    public void IPv6AddressesInOneSlash64ShareTheLimitAndIPv4AddressesDoNot()
    {
        var admission = Admission(Limit(1));

        Assert.NotNull(admission.TryAdmit(new ClientAddress(IPAddress.Parse("2001:db8:1:2::5"), true)));
        Assert.Null(admission.TryAdmit(new ClientAddress(IPAddress.Parse("2001:db8:1:2:abcd::9"), true)));
        Assert.NotNull(admission.TryAdmit(new ClientAddress(IPAddress.Parse("2001:db8:1:3::5"), true)));
        Assert.NotNull(admission.TryAdmit(new ClientAddress(IPAddress.Parse("203.0.113.7"), true)));
        Assert.NotNull(admission.TryAdmit(new ClientAddress(IPAddress.Parse("203.0.113.8"), true)));
    }

    [Fact]
    public void ClosingAConnectionFreesExactlyOneSlot()
    {
        var admission = Admission(Limit(2));
        var visitor = new ClientAddress(Visitor, true);
        var first = admission.TryAdmit(visitor)!;
        Assert.NotNull(admission.TryAdmit(visitor));

        first.Dispose();
        first.Dispose();

        Assert.NotNull(admission.TryAdmit(visitor));
        Assert.Null(admission.TryAdmit(visitor));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ZeroOrLessTurnsTheLimitOff(int limit)
    {
        var admission = Admission(Limit(limit));

        for (var i = 0; i < 50; i++) {
            Assert.NotNull(admission.TryAdmit(new ClientAddress(Visitor, true)));
        }
    }

    [Fact]
    public void AProxyWithoutAVisitorAddressIsNotLimited()
    {
        var admission = Admission(Limit(2));

        for (var i = 0; i < 50; i++) {
            Assert.NotNull(admission.TryAdmit(new ClientAddress(IPAddress.Loopback, false)));
        }
    }

    [Fact]
    public void ARefusalIsLoggedOncePerAddressPerMinute()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 10, 24, 12, 0, 0, TimeSpan.Zero));
        var logger = new RecordingLogger();
        var admission = new ConnectionAdmission(Limit(1), clock, logger);
        var visitor = new ClientAddress(Visitor, true);
        var other = new ClientAddress(IPAddress.Parse("203.0.113.8"), true);
        Assert.NotNull(admission.TryAdmit(visitor));
        Assert.NotNull(admission.TryAdmit(other));

        for (var i = 0; i < 5; i++) {
            Assert.Null(admission.TryAdmit(visitor));
        }

        Assert.Single(logger.Warnings);
        Assert.Contains("203.0.113.7", logger.Warnings[0]);

        Assert.Null(admission.TryAdmit(other));
        Assert.Equal(2, logger.Warnings.Count);

        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Null(admission.TryAdmit(visitor));
        Assert.Equal(2, logger.Warnings.Count);

        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Null(admission.TryAdmit(visitor));
        Assert.Equal(3, logger.Warnings.Count);
    }

    [Fact]
    public async Task TheGameServerRejectsConnectionsOverTheLimitBeforeTheUpgradeAndFreesSlotsOnClose()
    {
        using var provider = Services(Limit(2));
        var port = Start(provider).Port;
        var visitor = Visitor.ToString();
        using var first = await Connect(port, visitor: visitor);
        using var second = await Connect(port, visitor: visitor);

        using var third = new ClientWebSocket();
        third.Options.CollectHttpResponseDetails = true;
        third.Options.SetRequestHeader("X-Real-IP", visitor);
        using var timeout = new CancellationTokenSource(Timeout);
        await Assert.ThrowsAsync<WebSocketException>(() => third.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), timeout.Token));
        Assert.Equal(HttpStatusCode.TooManyRequests, third.HttpStatusCode);
        using var otherVisitor = await Connect(port, visitor: "203.0.113.8");

        first.Abort();
        await AssertSlotReleased(port, visitor);
    }

    [Fact]
    public async Task LocalConnectionsWithoutForwardedHeadersAreNotLimited()
    {
        using var provider = Services(Limit(1));
        var port = Start(provider).Port;
        using var first = await Connect(port);
        using var second = await Connect(port);

        Assert.Equal(WebSocketState.Open, first.State);
        Assert.Equal(WebSocketState.Open, second.State);
    }

    [Fact]
    public async Task ADirectWebSocketConnectionCountsBeforeItUpgrades()
    {
        var clock = new ConnectionClock();
        using var provider = Services(new() { TrustedProxies = [], MaxConnectionsPerIp = 1 }, clock);
        var port = Start(provider).Port;
        using var timeout = new CancellationTokenSource(Timeout);
        using var idle = new TcpClient();
        await idle.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
        await clock.Started.Task.WaitAsync(timeout.Token);

        await Assert.ThrowsAsync<WebSocketException>(() => Connect(port));

        idle.Dispose();
        await AssertSlotReleased(port);
    }

    [Fact]
    public async Task TheSessionKnowsTheForwardedVisitorAddress()
    {
        var capture = new SessionCapture();
        using var provider = Services(new(), packets: capture);
        using var connection = await Connect(Start(provider).Port, visitor: Visitor.ToString());
        using var timeout = new CancellationTokenSource(Timeout);
        await connection.SendAsync(Frame(7).AsMemory(), WebSocketMessageType.Binary, true, timeout.Token);

        Assert.Equal(new ClientAddress(Visitor, true), (await capture.Received.Task.WaitAsync(timeout.Token)).RemoteAddress);
    }

    private static NitroServerConfiguration Limit(int limit) => new() { MaxConnectionsPerIp = limit };

    private static ConnectionAdmission Admission(NitroServerConfiguration? options = null) =>
        new(options ?? new NitroServerConfiguration(), TimeProvider.System, NullLogger.Instance);

    private static NitroServerConfiguration Bind(Dictionary<string, string?> values)
    {
        var services = new ServiceCollection();
        Program.AddConfiguration<NitroServerConfiguration>(services, new ConfigurationBuilder().AddInMemoryCollection(values).Build().GetSection("Nitro"));
        using var provider = services.BuildServiceProvider();

        return provider.GetRequiredService<IOptions<NitroServerConfiguration>>().Value;
    }

    private static async Task AssertSlotReleased(int port, string? visitor = null)
    {
        using var timeout = new CancellationTokenSource(Timeout);

        while (true) {
            try {
                using var replacement = await Connect(port, visitor: visitor);
                Assert.Equal(WebSocketState.Open, replacement.State);

                return;
            }
            catch (WebSocketException) {
                await Task.Delay(20, timeout.Token);
            }
        }
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning) {
                Warnings.Add(formatter(state, exception));
            }
        }
    }
}
