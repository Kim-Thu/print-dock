using System.Text.Json;
using PrintDock.Core;
using PrintDock.Core.Contracts;

namespace PrintDock.Core.Tests;

public sealed class ContractTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 3, 30, 0, TimeSpan.Zero);
    private static readonly Guid Correlation = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static Evidence SampleEvidence() =>
        new("tcp.445", "TCP 445 reachable", "open", Now);

    private static SystemError SampleError() =>
        new("windows.spooler", "open-printer", 0x0000011B, "ERROR_INVALID_PRINTER_NAME", "Printer name is invalid.");

    private static DiagnosticResult SampleResult() => new(
        new DiagnosticId("NET.TCP_445"),
        DiagnosticStatus.Fail,
        "SMB port check failed.",
        new[] { SampleEvidence() },
        SampleError(),
        Now,
        TimeSpan.FromMilliseconds(250),
        Correlation);

    [Theory]
    [InlineData("NET.TCP_445")]
    [InlineData("PRINT.SERVICE_STATUS")]
    [InlineData("WIN.PRINT.RPC_POLICY")]
    [InlineData("LINUX.CUPS.SCHEDULER")]
    public void DiagnosticId_ValidStableIds_AreAccepted(string value)
    {
        Assert.Equal(value, new DiagnosticId(value).Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("net.tcp_445")]
    [InlineData("NETTCP445")]
    [InlineData("NET..TCP")]
    [InlineData("NET.TCP-445")]
    public void DiagnosticId_InvalidIds_Throw(string value)
    {
        Assert.ThrowsAny<ArgumentException>(() => new DiagnosticId(value));
    }

    [Fact]
    public void DiagnosticResult_PassWithError_Throws()
    {
        Assert.Throws<ArgumentException>(() => new DiagnosticResult(
            new DiagnosticId("NET.TCP_445"),
            DiagnosticStatus.Pass,
            "ok",
            Array.Empty<Evidence>(),
            SampleError(),
            Now,
            TimeSpan.Zero,
            Correlation));
    }

    [Fact]
    public void DiagnosticResult_FailWithoutErrorOrEvidence_Throws()
    {
        Assert.Throws<ArgumentException>(() => new DiagnosticResult(
            new DiagnosticId("NET.TCP_445"),
            DiagnosticStatus.Fail,
            "failed",
            Array.Empty<Evidence>(),
            null,
            Now,
            TimeSpan.Zero,
            Correlation));
    }

    [Fact]
    public void DiagnosticResult_Unsupported_IsDistinctFromFail()
    {
        DiagnosticResult result = new(
            new DiagnosticId("PRINT.SERVICE_STATUS"),
            DiagnosticStatus.Unsupported,
            "CUPS is not applicable on this platform.",
            Array.Empty<Evidence>(),
            null,
            Now,
            TimeSpan.Zero,
            Correlation);

        Assert.Equal(DiagnosticStatus.Unsupported, result.Status);
        Assert.NotEqual(DiagnosticStatus.Fail, result.Status);
    }

    [Fact]
    public void SystemError_NativeCodeHex_IsFormatted()
    {
        Assert.Equal("0x0000011B", SampleError().NativeCodeHex);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    [InlineData(double.NaN)]
    public void Hypothesis_ConfidenceOutOfRange_Throws(double confidence)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Hypothesis(
            "HYP.NETWORK_UNREACHABLE",
            "Server unreachable",
            "TCP probe failed.",
            confidence,
            Array.Empty<Evidence>(),
            Array.Empty<Evidence>(),
            Array.Empty<string>()));
    }

    [Fact]
    public void RepairResult_SuccessWithoutVerification_Throws()
    {
        Assert.Throws<ArgumentException>(() => new RepairResult(
            new RepairId("WIN.SPOOLER.RESTART"),
            RepairStatus.Success,
            "Restarted.",
            null,
            verified: false,
            Array.Empty<Evidence>(),
            Now,
            TimeSpan.FromSeconds(1),
            Correlation));
    }

    [Fact]
    public void RepairPlan_WithoutVerificationSteps_Throws()
    {
        Assert.Throws<ArgumentException>(() => new RepairPlan(
            new RepairId("WIN.SPOOLER.RESTART"),
            "Restart Print Spooler",
            PlatformKind.Windows,
            PrivilegeRequirement.Elevated,
            new[] { "Spooler is stopped." },
            new[] { "Restart the Print Spooler service." },
            Array.Empty<string>(),
            null));
    }

    [Fact]
    public void DiagnosticSession_RoundTripsThroughJson()
    {
        DiagnosticSession session = new(
            Correlation,
            PlatformKind.Linux,
            Now,
            Now.AddSeconds(2),
            new[] { SampleResult() },
            new[]
            {
                new Hypothesis(
                    "HYP.SMB_BLOCKED",
                    "SMB blocked",
                    "TCP 445 did not answer.",
                    0.7,
                    new[] { SampleEvidence() },
                    Array.Empty<Evidence>(),
                    new[] { "IPP probe result" }),
            });

        string json = JsonSerializer.Serialize(session, PrintDockJson.Options);
        DiagnosticSession? roundTripped =
            JsonSerializer.Deserialize<DiagnosticSession>(json, PrintDockJson.Options);

        Assert.NotNull(roundTripped);
        Assert.Equal(session.Id, roundTripped.Id);
        Assert.Equal(PlatformKind.Linux, roundTripped.Platform);
        Assert.Single(roundTripped.Results);
        Assert.Equal("NET.TCP_445", roundTripped.Results[0].Id.Value);
        Assert.Equal(DiagnosticStatus.Fail, roundTripped.Results[0].Status);
        Assert.Equal(TimeSpan.FromMilliseconds(250), roundTripped.Results[0].Duration);
        Assert.Equal(0x0000011B, roundTripped.Results[0].Error?.NativeCode);
        Assert.Single(roundTripped.Hypotheses);
        Assert.Contains("\"status\": \"Fail\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void RepairPlanAndResult_RoundTripThroughJson()
    {
        RepairPlan plan = new(
            new RepairId("LINUX.CUPS.RESTART"),
            "Restart CUPS",
            PlatformKind.Linux,
            PrivilegeRequirement.Elevated,
            new[] { "CUPS scheduler is stopped." },
            new[] { "Restart the CUPS service." },
            new[] { "CUPS scheduler reports running." },
            "No persistent change to roll back.");
        RepairResult result = new(
            plan.Id,
            RepairStatus.Partial,
            "CUPS restarted; one queue still disabled.",
            null,
            verified: true,
            new[] { SampleEvidence() },
            Now,
            TimeSpan.FromSeconds(3),
            Correlation);

        string planJson = JsonSerializer.Serialize(plan, PrintDockJson.Options);
        string resultJson = JsonSerializer.Serialize(result, PrintDockJson.Options);
        RepairPlan? planBack = JsonSerializer.Deserialize<RepairPlan>(planJson, PrintDockJson.Options);
        RepairResult? resultBack = JsonSerializer.Deserialize<RepairResult>(resultJson, PrintDockJson.Options);

        Assert.NotNull(planBack);
        Assert.True(planBack.RequiresConfirmation);
        Assert.Equal(PrivilegeRequirement.Elevated, planBack.Privilege);
        Assert.NotNull(resultBack);
        Assert.Equal(RepairStatus.Partial, resultBack.Status);
        Assert.Equal(TimeSpan.FromSeconds(3), resultBack.Duration);
    }
}
