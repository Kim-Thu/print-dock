using PrintDock.Core;

namespace PrintDock.Platform.Linux;

/// <summary>
/// Linux platform adapter. Capability implementations arrive with the
/// Phase 2B issues; Phase 0 only establishes
/// identity and the registration boundary.
/// </summary>
public sealed class LinuxPlatformAdapter : IPlatformAdapter
{
    public PlatformKind Platform => PlatformKind.Linux;
}
