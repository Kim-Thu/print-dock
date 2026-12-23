using PrintDock.Core.Contracts;
using PrintDock.Core.Targets;

namespace PrintDock.Core.Capabilities;

/// <summary>One printer share published by a remote server.</summary>
public sealed record RemoteShareInfo(
    string Name,
    string? ShareName,
    string? DriverName,
    uint StatusFlags);

/// <summary>
/// Remote share discovery outcome. SMB reachable, share exists, permission
/// granted and connection succeeds are distinct states and stay distinct here.
/// </summary>
public sealed record RemoteShareSnapshot(
    IReadOnlyList<RemoteShareInfo> Shares,
    bool ExactShareFound);

/// <summary>
/// Capability contract: discover remote printer shares and probe target
/// addressability at the least-mutating level. Diagnostics must never
/// auto-create a printer connection.
/// </summary>
public interface IRemoteShareInspector
{
    PlatformKind Platform { get; }

    Task<(IReadOnlyList<DiagnosticResult> Results, RemoteShareSnapshot? Snapshot)> InspectAsync(
        SmbPrinterTarget target,
        Guid correlationId,
        CancellationToken cancellationToken = default);
}
