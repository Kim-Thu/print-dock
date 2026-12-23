using PrintDock.Core.Targets;
using PrintDock.Platform.Windows.Repairs;
using PrintDock.Repairs;

namespace PrintDock.Platform.Windows.Tests;

public sealed class StaleConnectionRepairTests
{
    private sealed class FakeController : IPrinterConnectionController
    {
        public PrinterConnectionState State { get; set; } = PrinterConnectionState.Stale;
        public bool AddSucceeds { get; set; } = true;
        public List<string> Deleted { get; } = new();
        public List<string> Added { get; } = new();

        public ConnectionOperationResult Query(string uncPath) =>
            new(State == PrinterConnectionState.Healthy, State, null);

        public ConnectionOperationResult Delete(string uncPath)
        {
            Deleted.Add(uncPath);
            State = PrinterConnectionState.Missing;
            return new ConnectionOperationResult(true, State, null);
        }

        public ConnectionOperationResult Add(string uncPath)
        {
            Added.Add(uncPath);
            if (!AddSucceeds)
            {
                return new ConnectionOperationResult(false, PrinterConnectionState.Missing, 1801);
            }

            State = PrinterConnectionState.Healthy;
            return new ConnectionOperationResult(true, State, null);
        }
    }

    private static StaleConnectionRepair Create(FakeController controller) =>
        new(controller, new SmbPrinterTarget(
            ServerTarget.Parse("print-server"), PrinterShareName.Parse("HP LaserJet")));

    [Fact]
    public async Task HealthyConnection_NotDestroyed()
    {
        FakeController controller = new() { State = PrinterConnectionState.Healthy };
        StaleConnectionRepair repair = Create(controller);

        PreconditionCheck check = await repair.CheckPreconditionsAsync(CancellationToken.None);

        Assert.False(check.Satisfied);
        Assert.Empty(controller.Deleted);
    }

    [Fact]
    public async Task StaleConnection_ExactTargetRemovedAndReconnected()
    {
        FakeController controller = new() { State = PrinterConnectionState.Stale };
        StaleConnectionRepair repair = Create(controller);

        RepairOutcome outcome = await repair.ExecuteAsync(CancellationToken.None);
        VerificationOutcome verify = await repair.VerifyAsync(CancellationToken.None);

        Assert.True(outcome.Succeeded);
        Assert.True(verify.Verified);
        Assert.Equal(new[] { @"\\print-server\HP LaserJet" }, controller.Deleted);
        Assert.Equal(new[] { @"\\print-server\HP LaserJet" }, controller.Added);
    }

    [Fact]
    public async Task MissingConnection_ConnectsWithoutDelete()
    {
        FakeController controller = new() { State = PrinterConnectionState.Missing };
        StaleConnectionRepair repair = Create(controller);

        RepairOutcome outcome = await repair.ExecuteAsync(CancellationToken.None);

        Assert.True(outcome.Succeeded);
        Assert.Empty(controller.Deleted);
        Assert.Single(controller.Added);
    }

    [Fact]
    public async Task RemoveSucceedsReconnectFails_Partial()
    {
        FakeController controller = new()
        {
            State = PrinterConnectionState.Stale,
            AddSucceeds = false,
        };
        StaleConnectionRepair repair = Create(controller);

        RepairOutcome outcome = await repair.ExecuteAsync(CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.True(outcome.Partial);
    }
}
