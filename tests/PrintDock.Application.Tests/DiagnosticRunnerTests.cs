using System.Net;
using System.Net.NetworkInformation;
using PrintDock.Application.Diagnostics;
using PrintDock.Application.Presentation;
using PrintDock.Core.Contracts;
using PrintDock.Diagnostics.Hypotheses;
using PrintDock.Diagnostics.Network;

namespace PrintDock.Application.Tests;

public sealed class DiagnosticRunnerTests
{
    private sealed class FakeResolver : IHostResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) =>
            Task.FromResult(new[] { IPAddress.Parse("192.168.1.50") });
    }

    private sealed class FakePing : IPingSender
    {
        public Task<PingOutcome> SendAsync(IPAddress address, TimeSpan timeout, CancellationToken cancellationToken) =>
            Task.FromResult(PingOutcome.TimedOut);
    }

    private sealed class FakeTcp : ITcpConnector
    {
        public Task ConnectAsync(IPAddress address, int port, TimeSpan timeout, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private static DiagnosticRunner CreateRunner() => new(
        new HostResolutionProbe(new FakeResolver()),
        new ReachabilityProbe(new FakePing()),
        new TcpProbe(new FakeTcp()),
        new HypothesisEngine());

    [Fact]
    public async Task Run_ValidTarget_ProducesSessionResultsAndProgress()
    {
        List<DiagnosticProgress> progress = new();

        DiagnosticRunOutcome outcome = await CreateRunner().RunSmbAsync(
            "print-server", "HP LaserJet",
            new Progress<DiagnosticProgress>(progress.Add));

        Assert.Null(outcome.InputError);
        Assert.Contains(outcome.Session.Results, r => r.Id.Value == "NET.RESOLVE_HOST");
        Assert.Contains(outcome.Session.Results, r => r.Id.Value == "NET.TCP_445");
        Assert.All(outcome.Session.Results, r => Assert.Equal(outcome.Session.Id, r.CorrelationId));
        Assert.NotEmpty(outcome.Events);
        // ICMP timeout + TCP pass must not claim the server is offline.
        Assert.DoesNotContain(outcome.Session.Hypotheses, h => h.Id == "HYP.NETWORK_PATH_UNAVAILABLE");
    }

    [Fact]
    public async Task Run_InvalidInput_StopsBeforeProbesWithHypothesis()
    {
        DiagnosticRunOutcome outcome = await CreateRunner().RunSmbAsync(
            "server;evil", "Share");

        Assert.NotNull(outcome.InputError);
        Assert.Empty(outcome.Session.Results);
        Assert.Contains(outcome.Session.Hypotheses, h => h.Id == "HYP.INVALID_INPUT");
    }

    [Fact]
    public async Task Run_Cancelled_Throws()
    {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateRunner().RunSmbAsync(
                "print-server", "Share", cancellationToken: cancellation.Token));
    }

    [Fact]
    public void ResultRow_SimpleViewHidesErrorCodes_TechnicalShowsThem()
    {
        DiagnosticResult result = new(
            new DiagnosticId("NET.TCP_445"),
            DiagnosticStatus.Fail,
            "TCP 445 connect failed.",
            Array.Empty<Evidence>(),
            new SystemError("socket", "connect", 10060, "WSAETIMEDOUT", "Timed out."),
            DateTimeOffset.UtcNow,
            TimeSpan.FromMilliseconds(12),
            Guid.NewGuid());

        ResultRow row = ResultRow.From(result);

        Assert.DoesNotContain("10060", row.SimpleText, StringComparison.Ordinal);
        Assert.Contains("NET.TCP_445", row.TechnicalText, StringComparison.Ordinal);
        Assert.Contains("WSAETIMEDOUT", row.TechnicalText, StringComparison.Ordinal);
    }
}
