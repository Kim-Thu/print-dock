using System.Runtime.InteropServices;
using PrintDock.Core;
using PrintDock.Core.Capabilities;
using PrintDock.Core.Contracts;
using PrintDock.Core.Targets;

namespace PrintDock.Platform.Windows.Printing;

/// <summary>Raw remote-share outcome; native errors stay numeric.</summary>
public sealed record RawRemoteShareState(
    IReadOnlyList<RemoteShareInfo>? Shares,
    int? EnumerationNativeError,
    bool AddressabilityAttempted,
    int? AddressabilityNativeError,
    uint? AddressabilityStatusFlags);

public interface IWindowsRemoteShareSource
{
    RawRemoteShareState Read(SmbPrinterTarget target);
}

/// <summary>
/// Pure mapper: PRINT.REMOTE_SHARES (enumeration) and PRINT.CONNECTION_EXISTS
/// (addressability) stay separate results, so enumeration success plus
/// connect failure keeps both pieces of evidence. Access denied, share not
/// found, network path and RPC errors map to distinct symbolic names.
/// </summary>
public static class WindowsRemoteShareMapper
{
    public static (IReadOnlyList<DiagnosticResult> Results, RemoteShareSnapshot Snapshot) Map(
        RawRemoteShareState raw,
        SmbPrinterTarget target,
        Guid correlationId,
        DateTimeOffset observedAtUtc,
        TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(raw);
        ArgumentNullException.ThrowIfNull(target);
        List<DiagnosticResult> results = new();
        IReadOnlyList<RemoteShareInfo> shares = raw.Shares ?? Array.Empty<RemoteShareInfo>();
        bool exactFound = shares.Any(share =>
            string.Equals(share.ShareName, target.Share.Value, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(share.Name, target.ToUncPath(), StringComparison.OrdinalIgnoreCase));

        DiagnosticResult Make(
            string id, DiagnosticStatus status, string summary,
            IReadOnlyList<Evidence> evidence, SystemError? error = null) =>
            new(new DiagnosticId(id), status, summary, evidence, error,
                observedAtUtc, duration, correlationId);

        Evidence Ev(string key, string summary, string value) => new(key, summary, value, observedAtUtc);

        if (raw.Shares is null)
        {
            results.Add(Make(
                "PRINT.REMOTE_SHARES", DiagnosticStatus.Fail,
                "Remote printer shares could not be enumerated.",
                new[] { Ev("remote.server", "Remote server", target.Server.Host) },
                MapError("enum-remote-printers", raw.EnumerationNativeError)));
        }
        else
        {
            results.Add(Make(
                "PRINT.REMOTE_SHARES",
                exactFound ? DiagnosticStatus.Pass : DiagnosticStatus.Warning,
                exactFound
                    ? "Target share was found in the remote enumeration."
                    : "Remote enumeration succeeded but the target share was not listed.",
                new[]
                {
                    Ev("remote.shares", "Enumerated shares",
                        string.Join(", ", shares.Take(20)
                            .Select(s => s.ShareName ?? s.Name))),
                    Ev("remote.exact_share_found", "Exact share found", exactFound.ToString()),
                }));
        }

        if (!raw.AddressabilityAttempted)
        {
            results.Add(Make(
                "PRINT.CONNECTION_EXISTS", DiagnosticStatus.Skipped,
                "Addressability probe was not attempted.", Array.Empty<Evidence>()));
        }
        else if (raw.AddressabilityNativeError is null)
        {
            results.Add(Make(
                "PRINT.CONNECTION_EXISTS", DiagnosticStatus.Pass,
                "Target printer share is addressable without creating a connection.",
                new[]
                {
                    Ev("connection.target", "Connection target", target.ToUncPath()),
                    Ev("connection.status_flags", "Printer status flags",
                        raw.AddressabilityStatusFlags is null
                            ? "unknown"
                            : $"0x{raw.AddressabilityStatusFlags:X8}"),
                }));
        }
        else
        {
            results.Add(Make(
                "PRINT.CONNECTION_EXISTS", DiagnosticStatus.Fail,
                "Target printer share could not be opened.",
                new[] { Ev("connection.target", "Connection target", target.ToUncPath()) },
                MapError("open-printer", raw.AddressabilityNativeError)));
        }

        return (results, new RemoteShareSnapshot(shares, exactFound));
    }

    /// <summary>Native Win32 error to stable symbolic name; text stays generic.</summary>
    public static SystemError MapError(string operation, int? nativeCode)
    {
        string? symbolic = nativeCode switch
        {
            5 => "ERROR_ACCESS_DENIED",
            53 => "ERROR_BAD_NETPATH",
            67 => "ERROR_BAD_NET_NAME",
            1219 => "ERROR_SESSION_CREDENTIAL_CONFLICT",
            1326 => "ERROR_LOGON_FAILURE",
            1722 => "RPC_S_SERVER_UNAVAILABLE",
            1801 => "ERROR_INVALID_PRINTER_NAME",
            0x0000011B => "ERROR_INVALID_PRINTER_NAME",
            _ => null,
        };
        return new SystemError(
            "windows.smb", operation, nativeCode, symbolic,
            "Remote printer operation failed.");
    }
}

/// <summary>Read-only remote share inspector with a hard timeout.</summary>
public sealed class WindowsRemoteShareInspector : IRemoteShareInspector
{
    private readonly IWindowsRemoteShareSource _source;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _timeout;

    public WindowsRemoteShareInspector(
        IWindowsRemoteShareSource source,
        TimeProvider? timeProvider = null,
        TimeSpan? timeout = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _timeout = timeout ?? TimeSpan.FromSeconds(15);
    }

    public PlatformKind Platform => PlatformKind.Windows;

    public async Task<(IReadOnlyList<DiagnosticResult> Results, RemoteShareSnapshot? Snapshot)> InspectAsync(
        SmbPrinterTarget target,
        Guid correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        DateTimeOffset observedAt = _timeProvider.GetUtcNow();
        long start = _timeProvider.GetTimestamp();

        if (!OperatingSystem.IsWindows())
        {
            DiagnosticResult unsupported = new(
                new DiagnosticId("PRINT.REMOTE_SHARES"),
                DiagnosticStatus.Unsupported,
                "Windows remote share inspection is not applicable on this platform.",
                Array.Empty<Evidence>(), null, observedAt,
                _timeProvider.GetElapsedTime(start), correlationId);
            return (new[] { unsupported }, null);
        }

        RawRemoteShareState raw;
        try
        {
            raw = await Task.Run(() => _source.Read(target), cancellationToken)
                .WaitAsync(_timeout, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            raw = new RawRemoteShareState(null, 1460, true, 1460, null); // ERROR_TIMEOUT
        }

        (IReadOnlyList<DiagnosticResult> results, RemoteShareSnapshot snapshot) =
            WindowsRemoteShareMapper.Map(
                raw, target, correlationId, observedAt, _timeProvider.GetElapsedTime(start));
        return (results, snapshot);
    }
}

/// <summary>
/// Real source: EnumPrintersW with PRINTER_ENUM_NAME against \\server, then
/// OpenPrinterW on the exact UNC share (opens a handle only; it does not
/// create a printer connection) plus GetPrinterW level 2 status.
/// </summary>
public sealed class Win32RemoteShareSource : IWindowsRemoteShareSource
{
    private const uint PrinterEnumName = 0x00000008;

    public RawRemoteShareState Read(SmbPrinterTarget target)
    {
        string serverUnc = $@"\\{target.Server.Host}";
        (IReadOnlyList<RemoteShareInfo>? shares, int? enumerationError) = Enumerate(serverUnc);
        (bool attempted, int? addressabilityError, uint? statusFlags) = Probe(target.ToUncPath());
        return new RawRemoteShareState(shares, enumerationError, attempted, addressabilityError, statusFlags);
    }

    private static (IReadOnlyList<RemoteShareInfo>?, int?) Enumerate(string serverUnc)
    {
        NativeMethods.EnumPrinters(PrinterEnumName, serverUnc, 2, IntPtr.Zero, 0, out uint needed, out _);
        if (needed == 0)
        {
            int error = Marshal.GetLastWin32Error();
            return error == 122
                ? (Array.Empty<RemoteShareInfo>(), null)
                : (null, error);
        }

        IntPtr buffer = Marshal.AllocHGlobal((int)needed);
        try
        {
            if (!NativeMethods.EnumPrinters(
                    PrinterEnumName, serverUnc, 2, buffer, needed, out _, out uint returned))
            {
                return (null, Marshal.GetLastWin32Error());
            }

            List<RemoteShareInfo> shares = new();
            int structSize = Marshal.SizeOf<PrinterInfo2>();
            for (int i = 0; i < returned; i++)
            {
                PrinterInfo2 info = Marshal.PtrToStructure<PrinterInfo2>(buffer + (i * structSize));
                shares.Add(new RemoteShareInfo(
                    Marshal.PtrToStringUni(info.PrinterName) ?? string.Empty,
                    Marshal.PtrToStringUni(info.ShareName),
                    Marshal.PtrToStringUni(info.DriverName),
                    info.Status));
            }

            return (shares, null);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static (bool, int?, uint?) Probe(string uncPath)
    {
        if (!NativeMethods.OpenPrinter(uncPath, out IntPtr printer, IntPtr.Zero))
        {
            return (true, Marshal.GetLastWin32Error(), null);
        }

        try
        {
            NativeMethods.GetPrinter(printer, 2, IntPtr.Zero, 0, out uint needed);
            if (needed == 0)
            {
                return (true, null, null);
            }

            IntPtr buffer = Marshal.AllocHGlobal((int)needed);
            try
            {
                if (!NativeMethods.GetPrinter(printer, 2, buffer, needed, out _))
                {
                    return (true, null, null);
                }

                PrinterInfo2 info = Marshal.PtrToStructure<PrinterInfo2>(buffer);
                return (true, null, info.Status);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            NativeMethods.ClosePrinter(printer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PrinterInfo2
    {
        public IntPtr ServerName;
        public IntPtr PrinterName;
        public IntPtr ShareName;
        public IntPtr PortName;
        public IntPtr DriverName;
        public IntPtr Comment;
        public IntPtr Location;
        public IntPtr DevMode;
        public IntPtr SepFile;
        public IntPtr PrintProcessor;
        public IntPtr Datatype;
        public IntPtr Parameters;
        public IntPtr SecurityDescriptor;
        public uint Attributes;
        public uint Priority;
        public uint DefaultPriority;
        public uint StartTime;
        public uint UntilTime;
        public uint Status;
        public uint Jobs;
        public uint AveragePagesPerMinute;
    }

    private static class NativeMethods
    {
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, EntryPoint = "EnumPrintersW",
            ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EnumPrinters(
            uint flags, string? name, uint level, IntPtr buffer, uint bufferSize,
            out uint bytesNeeded, out uint returned);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, EntryPoint = "OpenPrinterW",
            ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool OpenPrinter(string printerName, out IntPtr printer, IntPtr defaults);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, EntryPoint = "GetPrinterW",
            ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetPrinter(
            IntPtr printer, uint level, IntPtr buffer, uint bufferSize, out uint bytesNeeded);

        [DllImport("winspool.drv", EntryPoint = "ClosePrinter",
            ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ClosePrinter(IntPtr printer);
    }
}
