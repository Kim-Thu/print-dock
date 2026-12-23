using PrintDock.Core.Contracts;

namespace PrintDock.Repairs;

public sealed record PreconditionCheck(
    bool Satisfied,
    string Message,
    IReadOnlyList<Evidence> Evidence);

public sealed record RepairOutcome(
    bool Succeeded,
    bool Partial,
    string Summary,
    SystemError? Error,
    IReadOnlyList<Evidence> Evidence,
    string? BeforeRef,
    string? AfterRef);

public sealed record VerificationOutcome(
    bool Verified,
    string Message,
    IReadOnlyList<Evidence> Evidence);

/// <summary>
/// One exact-target repair action. Implementations capture before state,
/// mutate only their target, and verify separately after mutation.
/// </summary>
public interface IRepairAction
{
    RepairPlan Plan { get; }

    /// <summary>Extra exact-target arguments for the elevated helper instance.</summary>
    IReadOnlyList<string> ElevatedArguments => Array.Empty<string>();

    Task<PreconditionCheck> CheckPreconditionsAsync(CancellationToken cancellationToken);

    Task<RepairOutcome> ExecuteAsync(CancellationToken cancellationToken);

    Task<VerificationOutcome> VerifyAsync(CancellationToken cancellationToken);
}

public enum ElevationOutcome
{
    AlreadyElevated,
    Granted,
    Declined,
    Failed,
}

/// <summary>
/// Least-privilege elevation: the app never runs elevated by default; only
/// the specific action that needs it triggers UAC/polkit, and cancelling
/// elevation is a normal outcome, not a crash.
/// </summary>
public interface IElevationService
{
    bool IsElevated { get; }

    Task<ElevationOutcome> RequestElevationAsync(
        RepairPlan plan, CancellationToken cancellationToken) =>
        RequestElevationAsync(plan, Array.Empty<string>(), cancellationToken);

    Task<ElevationOutcome> RequestElevationAsync(
        RepairPlan plan,
        IReadOnlyList<string> extraArguments,
        CancellationToken cancellationToken);
}

/// <summary>Repair event sink; Application adapts this to the session log.</summary>
public interface IRepairLog
{
    void PlanPresented(RepairPlan plan);

    void ResultRecorded(RepairPlan plan, RepairResult result);
}

/// <summary>
/// Repair orchestration with the safety gates in one place:
/// risk ceiling (MVP L1-L2) -> precondition -> explicit confirmation ->
/// least-privilege elevation -> execute -> separate verify. Success is
/// reported only when verification passes; half-done work is Partial.
/// </summary>
public sealed class RepairOrchestrator
{
    private readonly IElevationService? _elevation;
    private readonly IRepairLog? _log;
    private readonly TimeProvider _timeProvider;

    public RepairOrchestrator(
        IElevationService? elevation = null,
        IRepairLog? log = null,
        TimeProvider? timeProvider = null)
    {
        _elevation = elevation;
        _log = log;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<RepairResult> ExecuteAsync(
        IRepairAction action,
        Func<RepairPlan, Task<bool>> confirmAsync,
        Guid correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(confirmAsync);
        RepairPlan plan = action.Plan;
        DateTimeOffset started = _timeProvider.GetUtcNow();
        long startTimestamp = _timeProvider.GetTimestamp();

        RepairResult Finish(
            RepairStatus status, string summary, SystemError? error,
            bool verified, IReadOnlyList<Evidence> evidence)
        {
            RepairResult result = new(
                plan.Id, status, summary, error, verified, evidence,
                started, _timeProvider.GetElapsedTime(startTimestamp), correlationId);
            _log?.ResultRecorded(plan, result);
            return result;
        }

        if (plan.Risk == RepairRiskLevel.L3SystemConfiguration)
        {
            return Finish(
                RepairStatus.Unsupported,
                "System-configuration repairs (L3) are not executed by PrintDock MVP.",
                null, false, Array.Empty<Evidence>());
        }

        PreconditionCheck precondition = await action
            .CheckPreconditionsAsync(cancellationToken).ConfigureAwait(false);
        if (!precondition.Satisfied)
        {
            return Finish(
                RepairStatus.Skipped,
                $"Repair blocked: {precondition.Message}",
                null, false, precondition.Evidence);
        }

        _log?.PlanPresented(plan);
        bool confirmed = await confirmAsync(plan).ConfigureAwait(false);
        if (!confirmed)
        {
            return Finish(
                RepairStatus.Skipped,
                "Repair was not confirmed by the user; nothing was changed.",
                null, false, precondition.Evidence);
        }

        bool executedByElevatedHelper = false;
        if (plan.Privilege == PrivilegeRequirement.Elevated &&
            _elevation is not null && !_elevation.IsElevated)
        {
            ElevationOutcome elevation = await _elevation
                .RequestElevationAsync(plan, action.ElevatedArguments, cancellationToken)
                .ConfigureAwait(false);
            if (elevation == ElevationOutcome.Declined)
            {
                return Finish(
                    RepairStatus.Skipped,
                    "Elevation was cancelled; nothing was changed.",
                    null, false, precondition.Evidence);
            }

            if (elevation == ElevationOutcome.Failed)
            {
                return Finish(
                    RepairStatus.Failed,
                    "Elevation could not be obtained; nothing was changed.",
                    new SystemError("elevation", "request", null, "ELEVATION_FAILED",
                        "Elevation could not be obtained."),
                    false, precondition.Evidence);
            }

            // The elevated helper instance performed exactly this action and
            // exited successfully; executing again here would duplicate it.
            executedByElevatedHelper = elevation == ElevationOutcome.Granted;
        }

        RepairOutcome outcome = executedByElevatedHelper
            ? new RepairOutcome(
                true, false,
                "Repair executed by the elevated helper instance.",
                null, precondition.Evidence, null, null)
            : await action.ExecuteAsync(cancellationToken).ConfigureAwait(false);
        List<Evidence> evidence = new(outcome.Evidence);
        if (outcome.BeforeRef is not null)
        {
            evidence.Add(new Evidence("repair.before", "Before state", outcome.BeforeRef, started));
        }

        if (outcome.AfterRef is not null)
        {
            evidence.Add(new Evidence("repair.after", "After state", outcome.AfterRef, started));
        }

        if (!outcome.Succeeded)
        {
            return Finish(
                outcome.Partial ? RepairStatus.Partial : RepairStatus.Failed,
                outcome.Summary, outcome.Error, false, evidence);
        }

        VerificationOutcome verification = await action
            .VerifyAsync(cancellationToken).ConfigureAwait(false);
        evidence.AddRange(verification.Evidence);
        if (!verification.Verified)
        {
            return Finish(
                RepairStatus.Partial,
                $"{outcome.Summary} Verification did not confirm recovery: {verification.Message}",
                outcome.Error, false, evidence);
        }

        return Finish(
            outcome.Partial ? RepairStatus.Partial : RepairStatus.Success,
            outcome.Summary, null, true, evidence);
    }
}
