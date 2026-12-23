namespace PrintDock.Core.Contracts;

/// <summary>
/// Privilege a repair action needs. <see cref="Elevated"/> maps to
/// Administrator/UAC on Windows and root/polkit/sudo on Linux; the mapping
/// lives in the platform adapter, never in Core.
/// </summary>
public enum PrivilegeRequirement
{
    None,
    Elevated,
}
