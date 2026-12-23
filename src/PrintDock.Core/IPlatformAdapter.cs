namespace PrintDock.Core;

/// <summary>
/// Marker contract implemented by exactly one platform adapter per
/// <see cref="PlatformKind"/>. Capability contracts (print service, inventory,
/// connection) are added in issue #3; adapters implement them behind this identity.
/// </summary>
public interface IPlatformAdapter
{
    PlatformKind Platform { get; }
}
