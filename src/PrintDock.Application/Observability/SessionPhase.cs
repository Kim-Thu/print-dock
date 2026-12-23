namespace PrintDock.Application.Observability;

/// <summary>Pipeline phase a session log event belongs to.</summary>
public enum SessionPhase
{
    Diagnostic,
    Plan,
    Repair,
    Verify,
    Report,
}
