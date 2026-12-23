using PrintDock.Core.Capabilities;
using PrintDock.Core.Contracts;
using PrintDock.Platform.Linux.Discovery;
using PrintDock.Platform.Linux.Processes;

namespace PrintDock.Platform.Linux.Tests;

public sealed class LinuxDiscoveryTests
{
    private static readonly Guid Session = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 4, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Mapper_CupsAndSystemdPresent_AllPass()
    {
        RawLinuxEnvironment raw = new(
            "ubuntu", "Ubuntu", "24.04", "6.8.0", "X64", "host", false,
            HasSystemd: true, CupsClientAvailable: true, CupsSocketAvailable: true,
            IppClientAvailable: true, SambaClientAvailable: true);

        (IReadOnlyList<DiagnosticResult> results, LinuxCapabilityReport report) =
            LinuxDiscoveryMapper.Map(raw, Session, Now, TimeSpan.Zero);

        Assert.All(results, r => Assert.Equal(DiagnosticStatus.Pass, r.Status));
        Assert.Equal("ubuntu", report.DistroId);
        Assert.False(report.IsRoot);
    }

    [Fact]
    public void Mapper_CupsAndSambaMissing_UnavailableNotFail()
    {
        RawLinuxEnvironment raw = new(
            "alpine", "Alpine Linux", "3.20", "6.6.0", "Arm64", "host", false,
            HasSystemd: false, CupsClientAvailable: false, CupsSocketAvailable: false,
            IppClientAvailable: false, SambaClientAvailable: false);

        (IReadOnlyList<DiagnosticResult> results, _) =
            LinuxDiscoveryMapper.Map(raw, Session, Now, TimeSpan.Zero);

        Assert.Equal(DiagnosticStatus.Unavailable,
            results.Single(r => r.Id.Value == "LINUX.CUPS_CAPABILITY").Status);
        Assert.Equal(DiagnosticStatus.Unavailable,
            results.Single(r => r.Id.Value == "LINUX.SAMBA_CAPABILITY").Status);
        Assert.Equal(DiagnosticStatus.Warning,
            results.Single(r => r.Id.Value == "LINUX.SERVICE_MANAGER").Status);
        Assert.DoesNotContain(results, r => r.Status == DiagnosticStatus.Fail);
    }

    [Fact]
    public void OsRelease_ParsesQuotedValues()
    {
        IReadOnlyDictionary<string, string> values = LinuxEnvironmentSource.ParseOsRelease(
            "NAME=\"Ubuntu\"\nID=ubuntu\nVERSION_ID=\"24.04\"\n");

        Assert.Equal("Ubuntu", values["NAME"]);
        Assert.Equal("ubuntu", values["ID"]);
        Assert.Equal("24.04", values["VERSION_ID"]);
    }

    [Fact]
    public async Task SafeProcessRunner_RejectsShellLikeExecutable()
    {
        SafeProcessRunner runner = new();

        await Assert.ThrowsAsync<ArgumentException>(
            () => runner.RunAsync("lpstat; rm -rf /", Array.Empty<string>(), TimeSpan.FromSeconds(1)));
    }

    /// <summary>Real read-only discovery on the Linux CI lane, without root.</summary>
    [Fact]
    public async Task Collector_RealLinux_StructuredReport()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        LinuxCapabilityCollector collector = new(new LinuxEnvironmentSource());
        (IReadOnlyList<DiagnosticResult> results, LinuxCapabilityReport? report) =
            await collector.CollectAsync(Session);

        Assert.NotNull(report);
        Assert.Equal(4, results.Count);
        Assert.DoesNotContain(results, r => r.Status == DiagnosticStatus.Fail);
    }
}
