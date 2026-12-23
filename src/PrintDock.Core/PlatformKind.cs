namespace PrintDock.Core;

/// <summary>
/// Operating system family a platform adapter targets.
/// Protocol (SMB, IPP, IPPS) is modelled separately and never implies a platform.
/// </summary>
public enum PlatformKind
{
    Windows,
    Linux,
}
