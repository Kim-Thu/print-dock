using PrintDock.Core.Contracts;
using PrintDock.Diagnostics.Hypotheses;

namespace PrintDock.Diagnostics.Tests;

public sealed class HypothesisEngineTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 3, 30, 0, TimeSpan.Zero);
    private static readonly Guid Correlation = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private readonly HypothesisEngine _engine = new();

    private static DiagnosticResult Result(
        string id, DiagnosticStatus status, SystemError? error = null, string evidenceKey = "probe") =>
        new(
            new DiagnosticId(id),
            status,
            $"{id} {status}",
            status == DiagnosticStatus.Pass
                ? Array.Empty<Evidence>()
                : new[] { new Evidence(evidenceKey, "observed", status.ToString(), Now) },
            error,
            Now,
            TimeSpan.FromMilliseconds(10),
            Correlation);

    [Fact]
    public void IcmpFailTcpPass_DoesNotClaimServerOffline()
    {
        IReadOnlyList<Hypothesis> hypotheses = _engine.Analyze(new[]
        {
            Result("NET.REACHABILITY", DiagnosticStatus.Warning),
            Result("NET.TCP_445", DiagnosticStatus.Pass),
        });

        Assert.DoesNotContain(hypotheses, h => h.Id == "HYP.NETWORK_PATH_UNAVAILABLE");
    }

    [Fact]
    public void TcpFailIcmpPass_SmbUnavailableWithContradictingEvidence()
    {
        IReadOnlyList<Hypothesis> hypotheses = _engine.Analyze(new[]
        {
            Result("NET.REACHABILITY", DiagnosticStatus.Pass),
            Result("NET.TCP_445", DiagnosticStatus.Fail,
                new SystemError("socket", "connect", 10060, "WSAETIMEDOUT", "Timed out.")),
        });

        Hypothesis hypothesis = Assert.Single(hypotheses);
        Assert.Equal("HYP.SMB_UNAVAILABLE", hypothesis.Id);
        Assert.True(hypothesis.Confidence >= 0.7);
        Assert.NotNull(hypothesis.RecommendedAction);
    }

    [Fact]
    public void MultipleFailures_ProduceMultipleSortedHypotheses()
    {
        IReadOnlyList<Hypothesis> hypotheses = _engine.Analyze(new[]
        {
            Result("PRINT.SERVICE_STATUS", DiagnosticStatus.Fail,
                new SystemError("windows.spooler", "query-status", 1062, "ERROR_SERVICE_NOT_ACTIVE", "Stopped.")),
            Result("PRINT.CONNECTION_EXISTS", DiagnosticStatus.Fail,
                new SystemError("windows.smb", "open-printer", 5, "ERROR_ACCESS_DENIED", "Denied.")),
        });

        Assert.Equal(2, hypotheses.Count);
        Assert.True(hypotheses[0].Confidence >= hypotheses[1].Confidence);
        Assert.Contains(hypotheses, h => h.Id == "HYP.LOCAL_SPOOLER_STOPPED");
        Assert.Contains(hypotheses, h => h.Id == "HYP.PERMISSION_DENIED");
    }

    [Fact]
    public void Error11B_PolicyHypothesisWithoutRegistryRecipe()
    {
        IReadOnlyList<Hypothesis> hypotheses = _engine.Analyze(new[]
        {
            Result("PRINT.CONNECTION_EXISTS", DiagnosticStatus.Fail,
                new SystemError("windows.smb", "open-printer", 0x0000011B, "ERROR_INVALID_PRINTER_NAME", "Invalid.")),
        });

        Hypothesis policy = Assert.Single(hypotheses, h => h.Id == "HYP.POLICY_OR_RPC_RESTRICTION");
        Assert.Contains("No automatic registry change", policy.RecommendedAction, StringComparison.Ordinal);
        Assert.NotEmpty(policy.MissingEvidence);
    }

    [Fact]
    public void UnmatchedFailure_UnknownIsValidOutcome()
    {
        IReadOnlyList<Hypothesis> hypotheses = _engine.Analyze(new[]
        {
            Result("PRINT.INVENTORY", DiagnosticStatus.Fail,
                new SystemError("adapter", "inventory", 9999, "SOMETHING_NEW", "Failed.")),
        });

        Hypothesis hypothesis = Assert.Single(hypotheses);
        Assert.Equal("HYP.UNKNOWN", hypothesis.Id);
        Assert.NotEmpty(hypothesis.MissingEvidence);
    }

    [Fact]
    public void AllPass_NoHypotheses()
    {
        IReadOnlyList<Hypothesis> hypotheses = _engine.Analyze(new[]
        {
            Result("NET.RESOLVE_HOST", DiagnosticStatus.Pass),
            Result("NET.TCP_445", DiagnosticStatus.Pass),
        });

        Assert.Empty(hypotheses);
    }

    [Fact]
    public void InputError_InvalidInputHypothesis()
    {
        IReadOnlyList<Hypothesis> hypotheses = _engine.Analyze(
            Array.Empty<DiagnosticResult>(), "Server contains characters that are not allowed.");

        Hypothesis hypothesis = Assert.Single(hypotheses);
        Assert.Equal("HYP.INVALID_INPUT", hypothesis.Id);
    }

    [Fact]
    public void CupsUnavailable_LocalServiceUnavailableNotQueueProblem()
    {
        IReadOnlyList<Hypothesis> hypotheses = _engine.Analyze(new[]
        {
            Result("PRINT.SERVICE_STATUS", DiagnosticStatus.Unavailable),
            Result("PRINT.INVENTORY", DiagnosticStatus.Unsupported),
        });

        Hypothesis hypothesis = Assert.Single(hypotheses);
        Assert.Equal("HYP.LOCAL_SPOOLER_STOPPED", hypothesis.Id);
    }
}

public sealed class RpcTransportHypothesisTests
{
    [Fact]
    public void Connect709WithEnumerationPass_RpcTransportHypothesis()
    {
        Guid session = Guid.NewGuid();
        DiagnosticResult enumeration = new(
            new DiagnosticId("PRINT.REMOTE_SHARES"), DiagnosticStatus.Pass,
            "Share found.", Array.Empty<Evidence>(), null,
            DateTimeOffset.UtcNow, TimeSpan.Zero, session);
        DiagnosticResult connection = new(
            new DiagnosticId("PRINT.CONNECTION_EXISTS"), DiagnosticStatus.Fail,
            "Connect failed.",
            new[] { new Evidence("connection.target", "Target", @"\\print-server\HP", DateTimeOffset.UtcNow) },
            new SystemError("winspool", "open-printer", 1801,
                "ERROR_INVALID_PRINTER_NAME", "Invalid printer name."),
            DateTimeOffset.UtcNow, TimeSpan.Zero, session);

        IReadOnlyList<Hypothesis> hypotheses = new HypothesisEngine()
            .Analyze(new[] { enumeration, connection });

        Hypothesis rpc = Assert.Single(hypotheses, h => h.Id == "HYP.RPC_TRANSPORT_MISMATCH");
        Assert.Contains("No automatic registry change", rpc.RecommendedAction, StringComparison.Ordinal);
    }
}
