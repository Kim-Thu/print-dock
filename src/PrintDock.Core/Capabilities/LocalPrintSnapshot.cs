using PrintDock.Core.Contracts;
using PrintDock.Core.Targets;

namespace PrintDock.Core.Capabilities;

public enum PrintServiceState
{
    Running,
    Stopped,
    NotFound,
    Unavailable,
    Unknown,
}

/// <summary>One installed local/network printer or connection, read-only metadata.</summary>
public sealed record LocalPrinterInfo(
    string Name,
    string? ShareName,
    string? ServerName,
    string? PortName,
    string? DriverName,
    bool IsNetwork,
    bool IsShared,
    uint StatusFlags,
    int JobCount,
    int ErrorJobCount);

/// <summary>Structured local printing-subsystem snapshot.</summary>
public sealed record LocalPrintSnapshot(
    PrintServiceState ServiceState,
    IReadOnlyList<LocalPrinterInfo> Printers);

/// <summary>
/// Capability contract: inspect the local printing subsystem read-only.
/// Implementations must never restart services, clear queues or remove
/// printers/connections.
/// </summary>
public interface ILocalPrintInspector
{
    PlatformKind Platform { get; }

    Task<(IReadOnlyList<DiagnosticResult> Results, LocalPrintSnapshot? Snapshot)> InspectAsync(
        Guid correlationId,
        SmbPrinterTarget? target = null,
        CancellationToken cancellationToken = default);
}
