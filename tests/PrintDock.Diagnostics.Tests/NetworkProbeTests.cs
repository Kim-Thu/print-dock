using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using PrintDock.Core.Contracts;
using PrintDock.Core.Targets;
using PrintDock.Diagnostics.Network;

namespace PrintDock.Diagnostics.Tests;

public sealed class NetworkProbeTests
{
    private static readonly Guid Correlation = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly IPAddress Address = IPAddress.Parse("192.168.1.50");

    private sealed class FakeResolver(Func<Task<IPAddress[]>> behavior) : IHostResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) => behavior();
    }

    private sealed class FakeConnector(Func<Task> behavior) : ITcpConnector
    {
        public Task ConnectAsync(IPAddress address, int port, TimeSpan timeout, CancellationToken cancellationToken) =>
            behavior();
    }

    private sealed class FakePing(Func<Task<PingOutcome>> behavior) : IPingSender
    {
        public Task<PingOutcome> SendAsync(IPAddress address, TimeSpan timeout, CancellationToken cancellationToken) =>
            behavior();
    }

    [Fact]
    public async Task Resolution_HostnameResolves_PassWithAddresses()
    {
        HostResolutionProbe probe = new(new FakeResolver(() => Task.FromResult(new[] { Address })));

        (DiagnosticResult result, IPAddress[] addresses) =
            await probe.RunAsync(ServerTarget.Parse("print-server"), Correlation);

        Assert.Equal(DiagnosticStatus.Pass, result.Status);
        Assert.Equal("NET.RESOLVE_HOST", result.Id.Value);
        Assert.Single(addresses);
    }

    [Fact]
    public async Task Resolution_IpLiteral_SkipsDns()
    {
        HostResolutionProbe probe = new(new FakeResolver(
            () => throw new InvalidOperationException("DNS must not be called for IP literals.")));

        (DiagnosticResult result, IPAddress[] addresses) =
            await probe.RunAsync(ServerTarget.Parse("192.168.1.50"), Correlation);

        Assert.Equal(DiagnosticStatus.Pass, result.Status);
        Assert.Equal(Address, Assert.Single(addresses));
    }

    [Fact]
    public async Task Resolution_SocketError_FailWithNativeCode()
    {
        HostResolutionProbe probe = new(new FakeResolver(
            () => throw new SocketException((int)SocketError.HostNotFound)));

        (DiagnosticResult result, IPAddress[] addresses) =
            await probe.RunAsync(ServerTarget.Parse("no-such-host"), Correlation);

        Assert.Equal(DiagnosticStatus.Fail, result.Status);
        Assert.NotNull(result.Error);
        Assert.Empty(addresses);
    }

    [Fact]
    public async Task Reachability_PingTimeout_IsWarningNotFail()
    {
        ReachabilityProbe probe = new(new FakePing(() => Task.FromResult(PingOutcome.TimedOut)));

        DiagnosticResult result = await probe.RunAsync(Address, Correlation);

        Assert.Equal(DiagnosticStatus.Warning, result.Status);
        Assert.Equal("NET.REACHABILITY", result.Id.Value);
    }

    [Fact]
    public async Task Reachability_IcmpUnavailable_IsUnavailableNotFail()
    {
        ReachabilityProbe probe = new(new FakePing(() => throw new PingException("ICMP not available.")));

        DiagnosticResult result = await probe.RunAsync(Address, Correlation);

        Assert.Equal(DiagnosticStatus.Unavailable, result.Status);
    }

    [Fact]
    public async Task Tcp445_ConnectSucceeds_Pass()
    {
        TcpProbe probe = new(new FakeConnector(() => Task.CompletedTask));

        DiagnosticResult result = await probe.RunAsync(Address, Correlation);

        Assert.Equal(DiagnosticStatus.Pass, result.Status);
        Assert.Equal("NET.TCP_445", result.Id.Value);
    }

    [Fact]
    public async Task Tcp445_Refused_FailWithSocketError()
    {
        TcpProbe probe = new(new FakeConnector(
            () => throw new SocketException((int)SocketError.ConnectionRefused)));

        DiagnosticResult result = await probe.RunAsync(Address, Correlation);

        Assert.Equal(DiagnosticStatus.Fail, result.Status);
        Assert.Equal("ConnectionRefused", result.Error?.SymbolicName);
    }

    [Fact]
    public async Task Tcp445_Timeout_FailWithTimeoutError()
    {
        TcpProbe probe = new(new FakeConnector(() => throw new TimeoutException()));

        DiagnosticResult result = await probe.RunAsync(Address, Correlation);

        Assert.Equal(DiagnosticStatus.Fail, result.Status);
        Assert.Equal("TIMEOUT", result.Error?.SymbolicName);
    }

    [Fact]
    public async Task Tcp445_CallerCancellation_Propagates()
    {
        using CancellationTokenSource cancellation = new();
        TcpProbe probe = new(new FakeConnector(() =>
        {
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        }));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => probe.RunAsync(Address, Correlation, cancellationToken: cancellation.Token));
    }

    /// <summary>
    /// Configurable integration check: set PRINTDOCK_TEST_HOST (and optionally
    /// PRINTDOCK_TEST_PORT) to a real SMB host, run the Integration lane.
    /// Without the variables there is nothing real to probe.
    /// </summary>
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Tcp445_RealHost_WhenConfigured()
    {
        string? host = Environment.GetEnvironmentVariable("PRINTDOCK_TEST_HOST");
        if (string.IsNullOrWhiteSpace(host))
        {
            return;
        }

        int port = int.TryParse(
            Environment.GetEnvironmentVariable("PRINTDOCK_TEST_PORT"), out int parsed)
            ? parsed
            : TcpProbe.SmbPort;
        ServerTarget target = ServerTarget.Parse(host);
        HostResolutionProbe resolver = new(new DnsHostResolver());
        (DiagnosticResult resolution, IPAddress[] addresses) =
            await resolver.RunAsync(target, Correlation);
        Assert.Equal(DiagnosticStatus.Pass, resolution.Status);

        TcpProbe probe = new(new TcpClientConnector());
        DiagnosticResult result = await probe.RunAsync(addresses[0], Correlation, port);
        Assert.Equal(DiagnosticStatus.Pass, result.Status);
    }
}
