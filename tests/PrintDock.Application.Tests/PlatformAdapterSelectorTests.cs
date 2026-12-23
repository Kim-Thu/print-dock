using Microsoft.Extensions.DependencyInjection;
using PrintDock.Application;
using PrintDock.Core;

namespace PrintDock.Application.Tests;

public sealed class PlatformAdapterSelectorTests
{
    private sealed class FakeAdapter(PlatformKind platform) : IPlatformAdapter
    {
        public PlatformKind Platform => platform;
    }

    [Fact]
    public void Select_ReturnsAdapterForPlatform()
    {
        FakeAdapter windows = new(PlatformKind.Windows);
        FakeAdapter linux = new(PlatformKind.Linux);
        PlatformAdapterSelector selector = new(new IPlatformAdapter[] { windows, linux });

        Assert.Same(windows, selector.Select(PlatformKind.Windows));
        Assert.Same(linux, selector.Select(PlatformKind.Linux));
    }

    [Fact]
    public void Select_MissingPlatform_Throws()
    {
        PlatformAdapterSelector selector = new(new IPlatformAdapter[] { new FakeAdapter(PlatformKind.Linux) });

        Assert.Throws<InvalidOperationException>(() => selector.Select(PlatformKind.Windows));
    }

    [Fact]
    public void Constructor_DuplicatePlatform_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => new PlatformAdapterSelector(
            new IPlatformAdapter[] { new FakeAdapter(PlatformKind.Windows), new FakeAdapter(PlatformKind.Windows) }));
    }

    [Fact]
    public void FakeAdapter_RegisteredThroughDi_IsUsedByApplication()
    {
        ServiceCollection services = new();
        services.AddSingleton<IPlatformAdapter>(new FakeAdapter(PlatformKind.Linux));
        services.AddPrintDockApplication();

        using ServiceProvider provider = services.BuildServiceProvider();
        PlatformAdapterSelector selector = provider.GetRequiredService<PlatformAdapterSelector>();

        Assert.Equal(PlatformKind.Linux, selector.Select(PlatformKind.Linux).Platform);
    }
}
