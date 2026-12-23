using PrintDock.Core.Capabilities;
using PrintDock.Core.Contracts;
using PrintDock.Platform.Linux.Repairs;
using PrintDock.Repairs;

namespace PrintDock.Platform.Linux.Tests;

public sealed class CupsRepairsTests
{
    private sealed class FakeController : ICupsRepairController
    {
        public bool RestartSucceeds { get; set; } = true;
        public bool AcceptSucceeds { get; set; } = true;
        public List<string> Enabled { get; } = new();

        public Task<CupsRepairOperationResult> RestartSchedulerAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new CupsRepairOperationResult(RestartSucceeds, "fake"));

        public Task<CupsRepairOperationResult> EnableQueueAsync(
            string queueName, CancellationToken cancellationToken)
        {
            Enabled.Add(queueName);
            return Task.FromResult(new CupsRepairOperationResult(true, "fake"));
        }

        public Task<CupsRepairOperationResult> AcceptQueueAsync(
            string queueName, CancellationToken cancellationToken) =>
            Task.FromResult(new CupsRepairOperationResult(AcceptSucceeds, "fake"));
    }

    private sealed class FakeInspector(CupsSnapshot snapshot) : ICupsInspector
    {
        public CupsSnapshot Snapshot { get; set; } = snapshot;

        public Task<(IReadOnlyList<DiagnosticResult> Results, CupsSnapshot? Snapshot)> InspectAsync(
            Guid correlationId, CancellationToken cancellationToken = default) =>
            Task.FromResult<(IReadOnlyList<DiagnosticResult>, CupsSnapshot?)>(
                (Array.Empty<DiagnosticResult>(), Snapshot));
    }

    private static CupsSnapshot SnapshotWithQueue(bool enabled, bool accepting) => new(
        true,
        new[]
        {
            new CupsQueueInfo("Office", enabled, accepting,
                enabled ? "idle" : "disabled", "ipp://printer.local/ipp/print", true, 0),
            new CupsQueueInfo("Lab", true, true, "idle", "usb://HP/LaserJet", false, 0),
        },
        "Office");

    [Fact]
    public async Task DisabledQueue_ExactTargetEnabled()
    {
        FakeController controller = new();
        CupsQueueEnableRepair repair = new(
            controller, new FakeInspector(SnapshotWithQueue(false, false)), "Office");

        PreconditionCheck check = await repair.CheckPreconditionsAsync(CancellationToken.None);
        RepairOutcome outcome = await repair.ExecuteAsync(CancellationToken.None);

        Assert.True(check.Satisfied);
        Assert.True(outcome.Succeeded);
        Assert.Equal(new[] { "Office" }, controller.Enabled);
        Assert.Contains(outcome.Evidence, e => e.Key == "cups.queue.snapshot");
    }

    [Fact]
    public async Task HealthyQueue_NotRecreated()
    {
        FakeController controller = new();
        CupsQueueEnableRepair repair = new(
            controller, new FakeInspector(SnapshotWithQueue(true, true)), "Office");

        PreconditionCheck check = await repair.CheckPreconditionsAsync(CancellationToken.None);

        Assert.False(check.Satisfied);
        Assert.Empty(controller.Enabled);
    }

    [Fact]
    public async Task EnableOkAcceptFails_Partial()
    {
        FakeController controller = new() { AcceptSucceeds = false };
        CupsQueueEnableRepair repair = new(
            controller, new FakeInspector(SnapshotWithQueue(false, false)), "Office");

        RepairOutcome outcome = await repair.ExecuteAsync(CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.True(outcome.Partial);
    }

    [Theory]
    [InlineData("Office;rm")]
    [InlineData("../etc")]
    [InlineData("")]
    public void InvalidQueueName_Rejected(string queueName)
    {
        Assert.Throws<ArgumentException>(() => new CupsQueueEnableRepair(
            new FakeController(), new FakeInspector(SnapshotWithQueue(false, false)), queueName));
    }

    [Fact]
    public async Task CupsRestart_VerifiesSchedulerRunning()
    {
        FakeInspector inspector = new(new CupsSnapshot(false, Array.Empty<CupsQueueInfo>(), null));
        CupsRestartRepair repair = new(new FakeController(), inspector);

        RepairOutcome outcome = await repair.ExecuteAsync(CancellationToken.None);
        inspector.Snapshot = new CupsSnapshot(true, Array.Empty<CupsQueueInfo>(), null);
        VerificationOutcome verify = await repair.VerifyAsync(CancellationToken.None);

        Assert.True(outcome.Succeeded);
        Assert.True(verify.Verified);
        Assert.Equal(RepairRiskLevel.L1Reversible, repair.Plan.Risk);
    }
}
