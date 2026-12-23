using PrintDock.Core;

namespace PrintDock.Core.Tests;

public sealed class PlatformKindTests
{
    [Fact]
    public void PlatformKind_HasWindowsAndLinuxOnly()
    {
        Assert.Equal(
            new[] { PlatformKind.Windows, PlatformKind.Linux },
            Enum.GetValues<PlatformKind>());
    }
}
