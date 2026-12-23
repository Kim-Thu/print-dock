using System.Reflection;

namespace PrintDock.Diagnostics.Tests;

/// <summary>
/// ADR 0001 boundary: Diagnostics may depend on Core only — never on a platform
/// adapter, UI framework, or OS-specific assembly.
/// </summary>
public sealed class BoundaryTests
{
    [Fact]
    public void Assembly_ReferencesCoreAndNoPlatformAdapter()
    {
        Assembly assembly = Assembly.Load("PrintDock.Diagnostics");
        string[] references = assembly.GetReferencedAssemblies()
            .Select(name => name.Name ?? string.Empty)
            .ToArray();

        Assert.Contains("PrintDock.Core", references);
        Assert.DoesNotContain(references, name => name.StartsWith("PrintDock.Platform", StringComparison.Ordinal));
        Assert.DoesNotContain(references, name => name.StartsWith("Avalonia", StringComparison.Ordinal));
    }
}
