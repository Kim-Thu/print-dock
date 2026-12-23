using PrintDock.Core.Contracts;
using PrintDock.Core.Targets;

namespace PrintDock.Core.Capabilities;

/// <summary>
/// Linux remote printer diagnostics for both protocol families: IPP/IPPS
/// (CUPS/direct printers) and SMB (Windows/Samba shares). Protocols are
/// modeled as protocols, not operating systems. Authentication failure is
/// distinct from network failure; credentials are never persisted.
/// </summary>
public interface ILinuxRemoteInspector
{
    Task<IReadOnlyList<DiagnosticResult>> InspectIppAsync(
        IppPrinterTarget target,
        Guid correlationId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DiagnosticResult>> InspectSmbAsync(
        SmbPrinterTarget target,
        Guid correlationId,
        CancellationToken cancellationToken = default);
}
