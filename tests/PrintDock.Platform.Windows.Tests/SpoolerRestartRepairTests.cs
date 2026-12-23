using PrintDock.Core.Contracts;
using PrintDock.Platform.Windows.Repairs;
using PrintDock.Repairs;

namespace PrintDock.Platform.Windows.Tests;

public sealed class SpoolerRestartRepairTests
{
    private sealed class FakeController : IWindowsServiceController
    {
        public WindowsServiceState State { get; set; } = WindowsServiceState.Stopped;
        public bool Exists { get; set; } = true;
        public int StartCount { get; private set; }
        public int StopCount { get; private set; }

        public ServiceOperationResult QueryState(string serviceName) =>
            Exists
                ? new ServiceOperationResult(true, State, null)
                : new ServiceOperationResult(false, WindowsServiceState.Unknown, 1060);

        public ServiceOperationResult Start(string serviceName)
        {
            StartCount++;
            State = WindowsServiceState.Running;
            return new ServiceOperationResult(true, State, null);
        }

        public ServiceOperationResult Stop(string serviceName)
        {
            StopCount++;
            State = WindowsServiceState.Stopped;
            return new ServiceOperationResult(true, State, null);
        }
    }

    private static SpoolerRestartRepair Create(FakeController controller) =>
        new(controller, sanityCheck: _ => Task.FromResult(true),
            waitTimeout: TimeSpan.FromSeconds(2), pollInterval: TimeSpan.FromMilliseconds(1));

    [Fact]
    public async Task StoppedSpooler_StartsAndVerifies()
    {
        FakeController controller = new() { State = WindowsServiceState.Stopped };
        SpoolerRestartRepair repair = Create(controller);

        RepairOutcome outcome = await repair.ExecuteAsync(CancellationToken.None);
        VerificationOutcome verify = await repair.VerifyAsync(CancellationToken.None);

        Assert.True(outcome.Succeeded);
        Assert.True(verify.Verified);
        Assert.Equal(1, controller.StartCount);
        Assert.Equal(0, controller.StopCount);
        Assert.Equal("Stopped", outcome.BeforeRef);
        Assert.Equal("Running", outcome.AfterRef);
    }

    [Fact]
    public async Task RunningSpooler_RestartsSensibly()
    {
        FakeController controller = new() { State = WindowsServiceState.Running };
        SpoolerRestartRepair repair = Create(controller);

        RepairOutcome outcome = await repair.ExecuteAsync(CancellationToken.None);

        Assert.True(outcome.Succeeded);
        Assert.Equal(1, controller.StopCount);
        Assert.Equal(1, controller.StartCount);
    }

    [Fact]
    public async Task MissingService_PreconditionBlocks()
    {
        FakeController controller = new() { Exists = false };
        SpoolerRestartRepair repair = Create(controller);

        PreconditionCheck check = await repair.CheckPreconditionsAsync(CancellationToken.None);

        Assert.False(check.Satisfied);
    }

    [Fact]
    public void Plan_IsL1ElevatedNoRegistry()
    {
        SpoolerRestartRepair repair = Create(new FakeController());

        Assert.Equal(RepairRiskLevel.L1Reversible, repair.Plan.Risk);
        Assert.Equal(PrivilegeRequirement.Elevated, repair.Plan.Privilege);
        Assert.Contains(repair.Plan.Changes, c => c.Contains("Không chạm registry", StringComparison.Ordinal));
    }
}

public sealed class RpcPolicyProbeTests
{
    [Fact]
    public void Map_ReportsValuesReadOnly()
    {
        PrintDock.Core.Contracts.DiagnosticResult result =
            PrintDock.Platform.Windows.Printing.RpcPolicyProbe.Map(
                new PrintDock.Platform.Windows.Printing.RawRpcPolicy(1, null, 7),
                Guid.NewGuid(), DateTimeOffset.UtcNow, TimeSpan.Zero);

        Assert.Equal("WIN.PRINT.RPC_POLICY", result.Id.Value);
        Assert.Contains(result.Evidence, e => e.Key == "rpc.authn_level_privacy_enabled" && e.Value == "1");
        Assert.Contains(result.Evidence, e => e.Key == "rpc.use_named_pipe_protocol" && e.Value == "not-configured");
    }
}
