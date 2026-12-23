namespace PrintDock.Core.Contracts;

/// <summary>
/// Repair risk levels. MVP mutations are limited to L1-L2; L3 system
/// configuration changes (for example registry edits) are never executed
/// by the repair framework.
/// </summary>
public enum RepairRiskLevel
{
    L0ReadOnly,
    L1Reversible,
    L2StateMutation,
    L3SystemConfiguration,
}
