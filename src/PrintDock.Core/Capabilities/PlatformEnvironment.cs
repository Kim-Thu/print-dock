using PrintDock.Core.Contracts;

namespace PrintDock.Core.Capabilities;

/// <summary>
/// Structured execution-environment snapshot collected read-only at session
/// start. Fields that cannot be read are null and named in
/// <see cref="Warnings"/> instead of failing the session.
/// </summary>
public sealed record PlatformEnvironment(
    PlatformKind Platform,
    string? OsDescription,
    string? OsEdition,
    string? OsVersion,
    string? OsBuild,
    string Architecture,
    string ProcessArchitecture,
    string? Hostname,
    bool? IsElevated,
    string AppVersion,
    Guid SessionId,
    DateTimeOffset CollectedAtUtc,
    IReadOnlyList<string> Warnings);

/// <summary>Capability contract: collect the platform environment, read-only.</summary>
public interface IEnvironmentCollector
{
    PlatformKind Platform { get; }

    Task<(DiagnosticResult Result, PlatformEnvironment? Environment)> CollectAsync(
        Guid correlationId,
        CancellationToken cancellationToken = default);
}
