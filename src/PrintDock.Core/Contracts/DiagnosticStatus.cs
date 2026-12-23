namespace PrintDock.Core.Contracts;

/// <summary>
/// Outcome of one diagnostic check. Semantics follow ADR 0001:
/// <see cref="Unsupported"/> (capability does not apply to this platform or
/// protocol) and <see cref="Unavailable"/> (supported, but a dependency is
/// missing) are never failures of the user or the printer.
/// </summary>
public enum DiagnosticStatus
{
    Pass,
    Fail,
    Warning,
    Skipped,
    Unknown,
    Unsupported,
    Unavailable,
}
