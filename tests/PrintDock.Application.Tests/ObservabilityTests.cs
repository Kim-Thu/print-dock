using PrintDock.Application.Observability;
using PrintDock.Core;
using PrintDock.Core.Contracts;

namespace PrintDock.Application.Tests;

public sealed class ObservabilityTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 3, 30, 0, TimeSpan.Zero);
    private static readonly Guid Correlation = Guid.Parse("11111111-2222-3333-4444-555555555555");

    [Fact]
    public void Redactor_SensitiveKeysAndText_AreMasked()
    {
        Assert.Equal("***", Redactor.RedactValue("password", "hunter2"));
        Assert.Equal("***", Redactor.RedactValue("api_token", "abc123"));
        Assert.Equal("host=printer password=***", Redactor.RedactText("host=printer password=hunter2"));
        Assert.Equal("ipp://***@printer.local/ipp", Redactor.RedactText("ipp://user:pass@printer.local/ipp"));
        Assert.Equal("Authorization: Bearer ***", Redactor.RedactText("Authorization: Bearer abc.def-123"));
        Assert.Equal("printer.local", Redactor.RedactValue("host", "printer.local"));
    }

    [Fact]
    public void SessionLogEvent_ParametersAreRedactedAtConstruction()
    {
        SessionLogEvent logEvent = new(
            Now,
            Correlation,
            "diagnostics",
            "NET.TCP_445",
            SessionPhase.Diagnostic,
            LogStatus.Completed,
            new Dictionary<string, string> { ["host"] = "printer.local", ["password"] = "hunter2" },
            null,
            TimeSpan.FromMilliseconds(120),
            "smb://user:pass@printer.local/share",
            null);

        Assert.Equal("printer.local", logEvent.SafeParameters["host"]);
        Assert.Equal("***", logEvent.SafeParameters["password"]);
        Assert.Equal("smb://***@printer.local/share", logEvent.BeforeRef);
    }

    [Fact]
    public void InMemorySessionLog_KeepsOneCorrelationIdThroughSession()
    {
        InMemorySessionLog log = new();
        log.Write(new SessionLogEvent(
            Now, Correlation, "diagnostics", "NET.RESOLVE_HOST",
            SessionPhase.Diagnostic, LogStatus.Started, null, null, null, null, null));
        log.Write(new SessionLogEvent(
            Now.AddSeconds(1), Correlation, "report", "EXPORT",
            SessionPhase.Report, LogStatus.Completed, null, null, null, null, null));

        Assert.Equal(2, log.Events.Count);
        Assert.All(log.Events, e => Assert.Equal(Correlation, e.CorrelationId));
    }

    [Fact]
    public void SupportReport_PartialData_ExportsJsonAndMarkdown()
    {
        SupportReport report = new(
            "0.1.0",
            "Ubuntu 24.04",
            PlatformKind.Linux,
            "ipp://user:pass@printer.local/ipp",
            session: null,
            repairs: null,
            events: null,
            Now);

        string json = SupportReportExporter.ToJson(report);
        string markdown = SupportReportExporter.ToMarkdown(report);

        Assert.DoesNotContain("pass", json, StringComparison.Ordinal);
        Assert.Contains("redacted", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Not available (partial data)", markdown, StringComparison.Ordinal);
        Assert.Contains("No repairs recorded", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("user:pass", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void SupportReport_WithSession_ExportsProbesAndHypotheses()
    {
        DiagnosticSession session = new(
            Correlation,
            PlatformKind.Windows,
            Now,
            Now.AddSeconds(2),
            new[]
            {
                new DiagnosticResult(
                    new DiagnosticId("NET.TCP_445"),
                    DiagnosticStatus.Pass,
                    "SMB port reachable.",
                    Array.Empty<Evidence>(),
                    null,
                    Now,
                    TimeSpan.FromMilliseconds(50),
                    Correlation),
            },
            Array.Empty<Hypothesis>());
        SupportReport report = new(
            "0.1.0", "Windows 11", PlatformKind.Windows, "\\\\printer\\share",
            session, null, null, Now);

        string markdown = SupportReportExporter.ToMarkdown(report);

        Assert.Contains("NET.TCP_445", markdown, StringComparison.Ordinal);
        Assert.Contains(Correlation.ToString(), markdown, StringComparison.Ordinal);
    }
}
