using PrintDock.Core;

namespace PrintDock.Platform.Windows;

/// <summary>
/// Windows platform adapter. Capability implementations arrive with the
/// Phase 2A issues; Phase 0 only establishes
/// identity and the registration boundary.
/// </summary>
public sealed class WindowsPlatformAdapter : IPlatformAdapter
{
    public PlatformKind Platform => PlatformKind.Windows;
}
