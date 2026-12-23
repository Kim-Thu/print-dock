using System.Reflection;

namespace PrintDock.Repairs.Tests;

/// <summary>
/// ADR 0001 boundary: Repairs may depend on Core only — never on a platform
/// adapter or UI framework. The project reference to Core is declared in the
/// csproj; the compiler may trim it from assembly references until Repairs
/// code actually uses Core types (contracts arrive in issue #3), so this test
/// asserts the forbidden references are absent rather than Core being present.
/// </summary>
public sealed class BoundaryTests
{
    [Fact]
    public void Assembly_DoesNotReferencePlatformAdapterOrUi()
    {
        Assembly assembly = Assembly.Load("PrintDock.Repairs");
        string[] references = assembly.GetReferencedAssemblies()
            .Select(name => name.Name ?? string.Empty)
            .ToArray();

        Assert.DoesNotContain(references, name => name.StartsWith("PrintDock.Platform", StringComparison.Ordinal));
        Assert.DoesNotContain(references, name => name.StartsWith("Avalonia", StringComparison.Ordinal));
        Assert.All(
            references.Where(name => name.StartsWith("PrintDock.", StringComparison.Ordinal)),
            name => Assert.Equal("PrintDock.Core", name));
    }
}
