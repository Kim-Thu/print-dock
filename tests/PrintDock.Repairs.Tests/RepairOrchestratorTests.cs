using PrintDock.Core;
using PrintDock.Core.Contracts;

namespace PrintDock.Repairs.Tests;

public sealed class RepairOrchestratorTests
{
    private static readonly Guid Correlation = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private sealed class FakeAction : IRepairAction
    {
        public bool PreconditionSatisfied { get; init; } = true;
        public bool ExecuteSucceeds { get; init; } = true;
        public bool VerifyPasses { get; init; } = true;
        public int ExecuteCount { get; private set; }

        public RepairPlan Plan { get; init; } = new(
            new RepairId("WIN.SPOOLER.RESTART"),
            "Restart Print Spooler",
            PlatformKind.Windows,
            PrivilegeRequirement.Elevated,
            new[] { "Spooler is stopped." },
            new[] { "Restart the Print Spooler service." },
            new[] { "Spooler reports running." },
            null,
            RepairRiskLevel.L1Reversible,
            "Spooler stopped evidence.");

        public Task<PreconditionCheck> CheckPreconditionsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new PreconditionCheck(
                PreconditionSatisfied,
                PreconditionSatisfied ? "ok" : "spooler already running",
                Array.Empty<Evidence>()));

        public Task<RepairOutcome> ExecuteAsync(CancellationToken cancellationToken)
        {
            ExecuteCount++;
            return Task.FromResult(new RepairOutcome(
                ExecuteSucceeds, false,
                ExecuteSucceeds ? "Restarted." : "Restart failed.",
                null, Array.Empty<Evidence>(), "stopped", "running"));
        }

        public Task<VerificationOutcome> VerifyAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new VerificationOutcome(
                VerifyPasses, VerifyPasses ? "running" : "still stopped",
                Array.Empty<Evidence>()));
    }

    private sealed class FakeElevation(ElevationOutcome outcome) : IElevationService
    {
        public bool IsElevated => false;

        public Task<ElevationOutcome> RequestElevationAsync(
            RepairPlan plan,
            IReadOnlyList<string> extraArguments,
            CancellationToken cancellationToken) => Task.FromResult(outcome);
    }

    private sealed class RecordingLog : IRepairLog
    {
        public int Plans { get; private set; }
        public int Results { get; private set; }
        public void PlanPresented(RepairPlan plan) => Plans++;
        public void ResultRecorded(RepairPlan plan, RepairResult result) => Results++;
    }

    [Fact]
    public async Task PreconditionFalse_BlocksRepair()
    {
        FakeAction action = new() { PreconditionSatisfied = false };
        RepairOrchestrator orchestrator = new(new FakeElevation(ElevationOutcome.Granted));

        RepairResult result = await orchestrator.ExecuteAsync(
            action, _ => Task.FromResult(true), Correlation);

        Assert.Equal(RepairStatus.Skipped, result.Status);
        Assert.Equal(0, action.ExecuteCount);
    }

    [Fact]
    public async Task ConfirmationDeclined_NothingChanges()
    {
        FakeAction action = new();
        RepairOrchestrator orchestrator = new(new FakeElevation(ElevationOutcome.Granted));

        RepairResult result = await orchestrator.ExecuteAsync(
            action, _ => Task.FromResult(false), Correlation);

        Assert.Equal(RepairStatus.Skipped, result.Status);
        Assert.Equal(0, action.ExecuteCount);
    }

    [Fact]
    public async Task ElevationCancelled_HandledWithoutCrash()
    {
        FakeAction action = new();
        RepairOrchestrator orchestrator = new(new FakeElevation(ElevationOutcome.Declined));

        RepairResult result = await orchestrator.ExecuteAsync(
            action, _ => Task.FromResult(true), Correlation);

        Assert.Equal(RepairStatus.Skipped, result.Status);
        Assert.Equal(0, action.ExecuteCount);
    }

    [Fact]
    public async Task L3Risk_NeverExecuted()
    {
        FakeAction action = new()
        {
            Plan = new RepairPlan(
                new RepairId("WIN.REGISTRY.TWEAK"),
                "Registry tweak",
                PlatformKind.Windows,
                PrivilegeRequirement.Elevated,
                new[] { "x" }, new[] { "y" }, new[] { "z" }, null,
                RepairRiskLevel.L3SystemConfiguration),
        };
        RepairOrchestrator orchestrator = new(new FakeElevation(ElevationOutcome.Granted));

        RepairResult result = await orchestrator.ExecuteAsync(
            action, _ => Task.FromResult(true), Correlation);

        Assert.Equal(RepairStatus.Unsupported, result.Status);
        Assert.Equal(0, action.ExecuteCount);
    }

    [Fact]
    public async Task VerifyFails_PartialNotSuccess()
    {
        FakeAction action = new() { VerifyPasses = false };
        RepairOrchestrator orchestrator = new(new FakeElevation(ElevationOutcome.Granted));

        RepairResult result = await orchestrator.ExecuteAsync(
            action, _ => Task.FromResult(true), Correlation);

        Assert.Equal(RepairStatus.Partial, result.Status);
        Assert.False(result.Verified);
    }

    [Fact]
    public async Task HappyPath_SuccessVerifiedAndLogged()
    {
        FakeAction action = new();
        RecordingLog log = new();
        RepairOrchestrator orchestrator = new(new FakeElevation(ElevationOutcome.Granted), log);

        RepairResult result = await orchestrator.ExecuteAsync(
            action, _ => Task.FromResult(true), Correlation);

        Assert.Equal(RepairStatus.Success, result.Status);
        Assert.True(result.Verified);
        Assert.Equal(1, log.Plans);
        Assert.Equal(1, log.Results);
        // Elevation granted means the elevated helper performed the action;
        // the orchestrator must not execute it a second time here.
        Assert.Equal(0, action.ExecuteCount);
    }

    [Fact]
    public async Task NoElevationNeeded_ExecutesInProcessWithBeforeAfter()
    {
        FakeAction action = new()
        {
            Plan = new RepairPlan(
                new RepairId("WIN.CONNECTION.RECONNECT"),
                "Reconnect",
                PlatformKind.Windows,
                PrivilegeRequirement.None,
                new[] { "x" }, new[] { "y" }, new[] { "z" }, null,
                RepairRiskLevel.L2StateMutation),
        };
        RepairOrchestrator orchestrator = new();

        RepairResult result = await orchestrator.ExecuteAsync(
            action, _ => Task.FromResult(true), Correlation);

        Assert.Equal(RepairStatus.Success, result.Status);
        Assert.Equal(1, action.ExecuteCount);
        Assert.Contains(result.Evidence, e => e.Key == "repair.before");
        Assert.Contains(result.Evidence, e => e.Key == "repair.after");
    }
}
