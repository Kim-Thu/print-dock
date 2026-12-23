namespace PrintDock.Core.Contracts;

/// <summary>
/// Exact-target repair plan shown to the user before any mutation
/// (planning/elevation framework in issue #12). A plan always requires
/// confirmation; there is no silent repair path.
/// </summary>
public sealed record RepairPlan
{
    public RepairPlan(
        RepairId id,
        string title,
        PlatformKind platform,
        PrivilegeRequirement privilege,
        IReadOnlyList<string> preconditions,
        IReadOnlyList<string> changes,
        IReadOnlyList<string> verificationSteps,
        string? rollback,
        RepairRiskLevel risk = RepairRiskLevel.L1Reversible,
        string? reason = null)
    {
        Id = id;
        Title = Guard.NotNullOrWhiteSpace(title, nameof(title));
        Platform = platform;
        Privilege = privilege;
        Preconditions = Guard.Copy(preconditions, nameof(preconditions));
        Changes = Guard.Copy(changes, nameof(changes));
        VerificationSteps = Guard.Copy(verificationSteps, nameof(verificationSteps));
        Rollback = string.IsNullOrWhiteSpace(rollback) ? null : rollback.Trim();
        Risk = risk;
        Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();

        if (Changes.Count == 0)
        {
            throw new ArgumentException("A repair plan must describe at least one change.", nameof(changes));
        }

        if (VerificationSteps.Count == 0)
        {
            throw new ArgumentException(
                "A repair plan must describe how success is verified.", nameof(verificationSteps));
        }
    }

    public RepairId Id { get; }

    public string Title { get; }

    public PlatformKind Platform { get; }

    public PrivilegeRequirement Privilege { get; }

    public IReadOnlyList<string> Preconditions { get; }

    public IReadOnlyList<string> Changes { get; }

    public IReadOnlyList<string> VerificationSteps { get; }

    public string? Rollback { get; }

    public RepairRiskLevel Risk { get; }

    /// <summary>Why this repair is proposed, tied to diagnostic evidence.</summary>
    public string? Reason { get; }

    /// <summary>Always true: mutation requires explicit user confirmation.</summary>
    public bool RequiresConfirmation => true;
}
