using System.Runtime.InteropServices;
using PrintDock.Core.Contracts;

namespace PrintDock.Platform.Windows.Printing;

/// <summary>Raw read-only RPC policy values; null means not configured.</summary>
public sealed record RawRpcPolicy(
    uint? RpcAuthnLevelPrivacyEnabled,
    uint? RpcUseNamedPipeProtocol,
    uint? RpcProtocols);

/// <summary>
/// Read-only evidence for the 0x0000011b / 0x00000709 scenarios (issue #16):
/// reports RPC privacy enforcement and transport policy values exactly as
/// configured. It never writes registry values; relaxing RPC privacy is a
/// security-lowering change that requires its own explicit-consent flow.
/// </summary>
public static class RpcPolicyProbe
{
    public static DiagnosticResult Map(
        RawRpcPolicy raw, Guid correlationId, DateTimeOffset observedAtUtc, TimeSpan duration)
    {
        List<Evidence> evidence = new()
        {
            new Evidence("rpc.authn_level_privacy_enabled",
                "RpcAuthnLevelPrivacyEnabled (server enforcement)",
                raw.RpcAuthnLevelPrivacyEnabled?.ToString() ?? "not-configured", observedAtUtc),
            new Evidence("rpc.use_named_pipe_protocol",
                "RpcUseNamedPipeProtocol (client transport)",
                raw.RpcUseNamedPipeProtocol?.ToString() ?? "not-configured", observedAtUtc),
            new Evidence("rpc.protocols",
                "RpcProtocols (listener protocols)",
                raw.RpcProtocols?.ToString() ?? "not-configured", observedAtUtc),
        };
        return new DiagnosticResult(
            new DiagnosticId("WIN.PRINT.RPC_POLICY"),
            DiagnosticStatus.Pass,
            "RPC print policy values were read (read-only).",
            evidence, null, observedAtUtc, duration, correlationId);
    }

    public static RawRpcPolicy Read()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new RawRpcPolicy(null, null, null);
        }

        return new RawRpcPolicy(
            ReadDword(@"SYSTEM\CurrentControlSet\Control\Print", "RpcAuthnLevelPrivacyEnabled"),
            ReadDword(@"SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC", "RpcUseNamedPipeProtocol"),
            ReadDword(@"SOFTWARE\Policies\Microsoft\Windows NT\Printers\RPC", "RpcProtocols"));
    }

    private static uint? ReadDword(string subKey, string valueName)
    {
        uint type = 0;
        uint data = 0;
        uint size = sizeof(uint);
        try
        {
            int result = NativeMethods.RegGetValue(
                new IntPtr(unchecked((int)0x80000002)), // HKEY_LOCAL_MACHINE
                subKey, valueName, 0x00000018, // RRF_RT_REG_DWORD
                ref type, ref data, ref size);
            return result == 0 ? data : null;
        }
        catch (Exception exception) when (
            exception is EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
    }

    private static class NativeMethods
    {
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegGetValueW",
            ExactSpelling = true)]
        public static extern int RegGetValue(
            IntPtr key, string subKey, string value, uint flags,
            ref uint type, ref uint data, ref uint size);
    }
}
