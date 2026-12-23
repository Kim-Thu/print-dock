using Microsoft.Extensions.DependencyInjection;
using PrintDock.Core;
using PrintDock.Platform.Windows;

namespace PrintDock.Platform.Windows.Tests;

[Trait("Platform", "Windows")]
public sealed class WindowsPlatformAdapterTests
{
    [Fact]
    public void Adapter_ReportsWindowsPlatform()
    {
        Assert.Equal(PlatformKind.Windows, new WindowsPlatformAdapter().Platform);
    }

    [Fact]
    public void Registration_ResolvesAdapterThroughDi()
    {
        ServiceCollection services = new();
        services.AddWindowsPlatformAdapter();

        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.IsType<WindowsPlatformAdapter>(provider.GetRequiredService<IPlatformAdapter>());
    }
}
