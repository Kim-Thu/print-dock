using PrintDock.Core.Contracts;

namespace PrintDock.Core.Capabilities;

/// <summary>
/// Structured Linux capability report. Linux is not one distro or package
/// manager: every capability is detected, and missing CUPS/Samba is
/// Unavailable, not a crash.
/// </summary>
public sealed record LinuxCapabilityReport(
    string? DistroId,
    string? DistroName,
    string? DistroVersion,
    string? Kernel,
    string Architecture,
    string? Hostname,
    bool? IsRoot,
    bool HasSystemd,
    bool CupsClientAvailable,
    bool CupsSocketAvailable,
    bool IppClientAvailable,
    bool SambaClientAvailable,
    IReadOnlyList<string> Warnings);

public interface ILinuxCapabilityCollector
{
    Task<(IReadOnlyList<DiagnosticResult> Results, LinuxCapabilityReport? Report)> CollectAsync(
        Guid correlationId,
        CancellationToken cancellationToken = default);
}
