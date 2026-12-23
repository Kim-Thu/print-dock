using PrintDock.Core.Capabilities;
using PrintDock.Core.Contracts;
using PrintDock.Platform.Linux.Cups;

namespace PrintDock.Platform.Linux.Tests;

public sealed class CupsInspectionTests
{
    private static readonly Guid Session = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 4, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Parser_HealthyQueues_DefaultAndJobs()
    {
        RawCupsState raw = CupsLpstatParser.Parse(
            "scheduler is running\n",
            "printer Office is idle.  enabled since Tue 23 Dec 2026\n" +
            "printer Lab is idle.  enabled since Tue 23 Dec 2026\n" +
            "system default destination: Office\n",
            "device for Office: ipp://printer.local/ipp/print\n" +
            "device for Lab: usb://HP/LaserJet\n",
            "Office accepting requests since Tue 23 Dec 2026\n" +
            "Lab accepting requests since Tue 23 Dec 2026\n",
            "Office-12 user 1024 Tue 23 Dec 2026\n");

        Assert.True(raw.SchedulerRunning);
        Assert.Equal(2, raw.Queues!.Count);
        CupsQueueInfo office = raw.Queues.Single(q => q.Name == "Office");
        Assert.True(office.Enabled);
        Assert.True(office.Accepting);
        Assert.True(office.IsDefault);
        Assert.Equal(1, office.JobCount);
        Assert.Equal("Office", raw.DefaultQueue);
    }

    [Fact]
    public void Parser_DisabledQueueAndCredentialUri_Redacted()
    {
        RawCupsState raw = CupsLpstatParser.Parse(
            "scheduler is running\n",
            "printer Office disabled since Tue 23 Dec 2026 - Paused\n" +
            "no system default destination\n",
            "device for Office: smb://user:secret@print-server/Office\n",
            "Office not accepting requests since Tue 23 Dec 2026 - Paused\n",
            string.Empty);

        CupsQueueInfo office = Assert.Single(raw.Queues!);
        Assert.False(office.Enabled);
        Assert.False(office.Accepting);
        Assert.Equal("smb://***@print-server/Office", office.DeviceUri);
        Assert.DoesNotContain("secret", office.DeviceUri, StringComparison.Ordinal);
    }

    [Fact]
    public void Mapper_CupsUnavailable_DistinctFromQueueMissing()
    {
        RawCupsState raw = new(false, null, null, null, "lpstat not found");

        (IReadOnlyList<DiagnosticResult> results, _) =
            CupsMapper.Map(raw, Session, Now, TimeSpan.Zero);

        Assert.Equal(DiagnosticStatus.Unavailable,
            results.Single(r => r.Id.Value == "PRINT.SERVICE_STATUS").Status);
        Assert.Equal(DiagnosticStatus.Unsupported,
            results.Single(r => r.Id.Value == "PRINT.INVENTORY").Status);
    }

    [Fact]
    public void Mapper_DisabledQueue_StructuredFail()
    {
        RawCupsState raw = CupsLpstatParser.Parse(
            "scheduler is running\n",
            "printer Office disabled since Tue 23 Dec 2026 - Paused\n",
            "device for Office: ipp://printer.local/ipp/print\n",
            "Office not accepting requests since Tue 23 Dec 2026\n",
            "Office-7 user 512 Tue 23 Dec 2026\n");

        (IReadOnlyList<DiagnosticResult> results, CupsSnapshot snapshot) =
            CupsMapper.Map(raw, Session, Now, TimeSpan.Zero);

        Assert.Equal(DiagnosticStatus.Fail,
            results.Single(r => r.Id.Value == "LINUX.CUPS.QUEUE_STATE").Status);
        Assert.Equal(DiagnosticStatus.Warning,
            results.Single(r => r.Id.Value == "PRINT.QUEUE").Status);
        Assert.Single(snapshot.Queues);
    }

    [Fact]
    public void Mapper_SchedulerStopped_Fail()
    {
        RawCupsState raw = CupsLpstatParser.Parse(
            "scheduler is not running\n", string.Empty, string.Empty, string.Empty, string.Empty);

        (IReadOnlyList<DiagnosticResult> results, _) =
            CupsMapper.Map(raw, Session, Now, TimeSpan.Zero);

        Assert.Equal(DiagnosticStatus.Fail,
            results.Single(r => r.Id.Value == "PRINT.SERVICE_STATUS").Status);
    }

    /// <summary>Real read-only inspection on Linux CI; CUPS may be absent there,
    /// which must surface as Unavailable, not a crash.</summary>
    [Fact]
    public async Task Inspector_RealLinux_StructuredResults()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        CupsInspector inspector = new(new LpstatCupsSource(
            new PrintDock.Platform.Linux.Processes.SafeProcessRunner()));
        (IReadOnlyList<DiagnosticResult> results, CupsSnapshot? snapshot) =
            await inspector.InspectAsync(Session);

        Assert.NotNull(snapshot);
        Assert.Contains(results, r => r.Id.Value == "PRINT.SERVICE_STATUS");
    }
}
