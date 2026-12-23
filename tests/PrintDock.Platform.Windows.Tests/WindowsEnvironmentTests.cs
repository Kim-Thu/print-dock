using PrintDock.Core.Capabilities;
using PrintDock.Core.Contracts;
using PrintDock.Platform.Windows.Environment;

namespace PrintDock.Platform.Windows.Tests;

public sealed class WindowsEnvironmentTests
{
    private static readonly Guid Session = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 4, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Mapper_FullRawValues_PassWithSnapshot()
    {
        RawWindowsEnvironment raw = new(
            "Microsoft Windows 11", "Professional", "10.0.26100.0", "26100",
            "X64", "X64", "DESKTOP-1", false);

        (DiagnosticResult result, PlatformEnvironment environment) =
            WindowsEnvironmentMapper.Map(raw, "0.1.0", Session, Now, TimeSpan.FromMilliseconds(5));

        Assert.Equal(DiagnosticStatus.Pass, result.Status);
        Assert.Equal("ENV.WINDOWS_CONTEXT", result.Id.Value);
        Assert.Equal("26100", environment.OsBuild);
        Assert.False(environment.IsElevated);
        Assert.Empty(environment.Warnings);
    }

    [Fact]
    public void Mapper_MissingFields_WarningNotCrash()
    {
        RawWindowsEnvironment raw = new(null, null, null, null, "Arm64", "Arm64", null, null);

        (DiagnosticResult result, PlatformEnvironment environment) =
            WindowsEnvironmentMapper.Map(raw, "0.1.0", Session, Now, TimeSpan.Zero);

        Assert.Equal(DiagnosticStatus.Warning, result.Status);
        Assert.Null(environment.OsBuild);
        Assert.Null(environment.IsElevated);
        Assert.NotEmpty(environment.Warnings);
    }

    /// <summary>
    /// Real read-only collection on the Windows CI lane: build and elevation
    /// must be readable without admin. On other OSes there is nothing to read.
    /// </summary>
    [Fact]
    public async Task Collector_RealWindows_ReadsBuildAndElevation()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        WindowsEnvironmentCollector collector = new(new WindowsEnvironmentSource(), "0.1.0-test");
        (DiagnosticResult result, PlatformEnvironment? environment) =
            await collector.CollectAsync(Session);

        Assert.NotNull(environment);
        Assert.False(string.IsNullOrWhiteSpace(environment.OsBuild));
        Assert.NotNull(environment.IsElevated);
        Assert.NotEqual(DiagnosticStatus.Fail, result.Status);
    }
}
