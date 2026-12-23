using PrintDock.Core.Contracts;

namespace PrintDock.Core.Capabilities;

/// <summary>One CUPS queue. DeviceUri is already credential-redacted.</summary>
public sealed record CupsQueueInfo(
    string Name,
    bool Enabled,
    bool Accepting,
    string State,
    string? DeviceUri,
    bool IsDefault,
    int JobCount);

/// <summary>Structured CUPS snapshot; SchedulerRunning null means unknown.</summary>
public sealed record CupsSnapshot(
    bool? SchedulerRunning,
    IReadOnlyList<CupsQueueInfo> Queues,
    string? DefaultQueue);

/// <summary>Capability contract: inspect CUPS read-only, without root.</summary>
public interface ICupsInspector
{
    Task<(IReadOnlyList<DiagnosticResult> Results, CupsSnapshot? Snapshot)> InspectAsync(
        Guid correlationId,
        CancellationToken cancellationToken = default);
}
