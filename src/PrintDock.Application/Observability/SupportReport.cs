using PrintDock.Core;
using PrintDock.Core.Contracts;

namespace PrintDock.Application.Observability;

/// <summary>
/// Support report payload. Every section except identity may be missing:
/// export must tolerate partial data (for example a session that crashed
/// before diagnostics completed).
/// </summary>
public sealed record SupportReport
{
    public SupportReport(
        string appVersion,
        string operatingSystem,
        PlatformKind platform,
        string? target,
        DiagnosticSession? session,
        IReadOnlyList<RepairResult>? repairs,
        IReadOnlyList<SessionLogEvent>? events,
        DateTimeOffset generatedAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(operatingSystem);

        AppVersion = appVersion.Trim();
        OperatingSystem = operatingSystem.Trim();
        Platform = platform;
        Target = string.IsNullOrWhiteSpace(target) ? null : Redactor.RedactText(target.Trim());
        Session = session;
        Repairs = repairs?.ToArray() ?? Array.Empty<RepairResult>();
        Events = events?.ToArray() ?? Array.Empty<SessionLogEvent>();
        GeneratedAtUtc = generatedAtUtc;
    }

    public string AppVersion { get; }

    public string OperatingSystem { get; }

    public PlatformKind Platform { get; }

    public string? Target { get; }

    public DiagnosticSession? Session { get; }

    public IReadOnlyList<RepairResult> Repairs { get; }

    public IReadOnlyList<SessionLogEvent> Events { get; }

    public DateTimeOffset GeneratedAtUtc { get; }

    public string RedactionNote =>
        "Credentials, tokens and URI user-info are redacted before logging and again on export.";
}
