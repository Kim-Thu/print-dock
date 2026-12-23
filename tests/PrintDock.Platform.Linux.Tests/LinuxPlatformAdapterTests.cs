using Microsoft.Extensions.DependencyInjection;
using PrintDock.Core;
using PrintDock.Platform.Linux;

namespace PrintDock.Platform.Linux.Tests;

[Trait("Platform", "Linux")]
public sealed class LinuxPlatformAdapterTests
{
    [Fact]
    public void Adapter_ReportsLinuxPlatform()
    {
        Assert.Equal(PlatformKind.Linux, new LinuxPlatformAdapter().Platform);
    }

    [Fact]
    public void Registration_ResolvesAdapterThroughDi()
    {
        ServiceCollection services = new();
        services.AddLinuxPlatformAdapter();

        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.IsType<LinuxPlatformAdapter>(provider.GetRequiredService<IPlatformAdapter>());
    }
}
