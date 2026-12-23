using PrintDock.Core.Capabilities;
using PrintDock.Core.Contracts;
using PrintDock.Core.Targets;
using PrintDock.Platform.Windows.Printing;

namespace PrintDock.Platform.Windows.Tests;

public sealed class WindowsPrintInspectionTests
{
    private static readonly Guid Session = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 4, 30, 0, TimeSpan.Zero);

    private static LocalPrinterInfo Printer(
        string name, uint status = 0, int jobs = 0, int errorJobs = 0, string? driver = "Driver") =>
        new(name, null, null, "USB001", driver, false, false, status, jobs, errorJobs);

    [Fact]
    public void Mapper_SpoolerStopped_InventoryUnknownNotCrash()
    {
        RawWindowsPrintState raw = new(PrintServiceState.Stopped, 1062, null, 1722);

        (IReadOnlyList<DiagnosticResult> results, LocalPrintSnapshot snapshot) =
            WindowsPrintMapper.Map(raw, null, Session, Now, TimeSpan.Zero);

        Assert.Equal(DiagnosticStatus.Fail,
            results.Single(r => r.Id.Value == "PRINT.LOCAL_SPOOLER").Status);
        Assert.Equal(DiagnosticStatus.Unknown,
            results.Single(r => r.Id.Value == "PRINT.LOCAL_INVENTORY").Status);
        Assert.Empty(snapshot.Printers);
    }

    [Fact]
    public void Mapper_HealthyInventory_AllPassAndConnectionFound()
    {
        SmbPrinterTarget target = new(
            ServerTarget.Parse("print-server"), PrinterShareName.Parse("HP LaserJet"));
        RawWindowsPrintState raw = new(
            PrintServiceState.Running, null,
            new[] { Printer(@"\\print-server\HP LaserJet"), Printer("Local PDF") },
            null);

        (IReadOnlyList<DiagnosticResult> results, _) =
            WindowsPrintMapper.Map(raw, target, Session, Now, TimeSpan.Zero);

        Assert.All(results, r => Assert.Equal(DiagnosticStatus.Pass, r.Status));
    }

    [Fact]
    public void Mapper_StaleConnectionAndErrorQueue_Warnings()
    {
        SmbPrinterTarget target = new(
            ServerTarget.Parse("old-server"), PrinterShareName.Parse("Share"));
        RawWindowsPrintState raw = new(
            PrintServiceState.Running, null,
            new[] { Printer(@"\\old-server\Share", status: 0x80, jobs: 2, errorJobs: 1) },
            null);

        (IReadOnlyList<DiagnosticResult> results, _) =
            WindowsPrintMapper.Map(raw, target, Session, Now, TimeSpan.Zero);

        Assert.Equal(DiagnosticStatus.Warning,
            results.Single(r => r.Id.Value == "PRINT.CONNECTION").Status);
        Assert.Equal(DiagnosticStatus.Warning,
            results.Single(r => r.Id.Value == "PRINT.QUEUE").Status);
    }

    [Fact]
    public void Mapper_TargetNotInstalled_ConnectionWarning()
    {
        SmbPrinterTarget target = new(
            ServerTarget.Parse("print-server"), PrinterShareName.Parse("Missing"));
        RawWindowsPrintState raw = new(
            PrintServiceState.Running, null, new[] { Printer("Local PDF") }, null);

        (IReadOnlyList<DiagnosticResult> results, _) =
            WindowsPrintMapper.Map(raw, target, Session, Now, TimeSpan.Zero);

        Assert.Equal(DiagnosticStatus.Warning,
            results.Single(r => r.Id.Value == "PRINT.CONNECTION").Status);
    }

    /// <summary>Real read-only inspection on the Windows CI lane; must not crash
    /// regardless of spooler/printer state on the runner.</summary>
    [Fact]
    public async Task Inspector_RealWindows_StructuredResults()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        WindowsLocalPrintInspector inspector = new(new Win32PrintSource());
        (IReadOnlyList<DiagnosticResult> results, LocalPrintSnapshot? snapshot) =
            await inspector.InspectAsync(Session);

        Assert.NotNull(snapshot);
        Assert.Equal(5, results.Count);
        Assert.Contains(results, r => r.Id.Value == "PRINT.LOCAL_SPOOLER");
        Assert.Contains(results, r => r.Id.Value == "PRINT.LOCAL_INVENTORY");
    }
}
