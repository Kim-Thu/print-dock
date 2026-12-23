using System.Runtime.InteropServices;
using PrintDock.Core.Capabilities;

namespace PrintDock.Platform.Windows.Printing;

/// <summary>
/// Real read-only Win32 source: service state via SCM query, printers via
/// EnumPrintersW level 2, jobs via EnumJobsW level 1. No localized CLI text,
/// no mutation of services, queues, printers or connections.
/// </summary>
public sealed class Win32PrintSource : IWindowsPrintSource
{
    private const uint PrinterEnumLocal = 0x00000002;
    private const uint PrinterEnumConnections = 0x00000004;
    private const uint PrinterAttributeNetwork = 0x00000010;
    private const uint PrinterAttributeShared = 0x00000008;
    private const uint JobStatusError = 0x00000002;

    public RawWindowsPrintState Read()
    {
        (PrintServiceState serviceState, int? serviceError) = ReadSpoolerState();
        (IReadOnlyList<LocalPrinterInfo>? printers, int? inventoryError) = ReadPrinters();
        return new RawWindowsPrintState(serviceState, serviceError, printers, inventoryError);
    }

    private static (PrintServiceState, int?) ReadSpoolerState()
    {
        IntPtr scManager = NativeMethods.OpenSCManager(null, null, 0x0001); // SC_MANAGER_CONNECT
        if (scManager == IntPtr.Zero)
        {
            return (PrintServiceState.Unknown, Marshal.GetLastWin32Error());
        }

        try
        {
            IntPtr service = NativeMethods.OpenService(scManager, "Spooler", 0x0004); // SERVICE_QUERY_STATUS
            if (service == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                return (error == 1060 ? PrintServiceState.NotFound : PrintServiceState.Unknown, error);
            }

            try
            {
                // SERVICE_STATUS_PROCESS is 36 bytes; dwCurrentState is first.
                byte[] buffer = new byte[36];
                if (!NativeMethods.QueryServiceStatusEx(
                        service, 0, buffer, (uint)buffer.Length, out _))
                {
                    return (PrintServiceState.Unknown, Marshal.GetLastWin32Error());
                }

                uint state = BitConverter.ToUInt32(buffer, 0);
                return state switch
                {
                    4 => (PrintServiceState.Running, null), // SERVICE_RUNNING
                    1 => (PrintServiceState.Stopped, null), // SERVICE_STOPPED
                    _ => (PrintServiceState.Unknown, null),
                };
            }
            finally
            {
                NativeMethods.CloseServiceHandle(service);
            }
        }
        finally
        {
            NativeMethods.CloseServiceHandle(scManager);
        }
    }

    private static (IReadOnlyList<LocalPrinterInfo>?, int?) ReadPrinters()
    {
        uint flags = PrinterEnumLocal | PrinterEnumConnections;
        NativeMethods.EnumPrinters(flags, null, 2, IntPtr.Zero, 0, out uint needed, out _);
        if (needed == 0)
        {
            int error = Marshal.GetLastWin32Error();
            // ERROR_INSUFFICIENT_BUFFER (122) is expected on the sizing call;
            // anything else with no size means enumeration is unavailable.
            return error == 122 ? (Array.Empty<LocalPrinterInfo>(), null) : (null, error);
        }

        IntPtr buffer = Marshal.AllocHGlobal((int)needed);
        try
        {
            if (!NativeMethods.EnumPrinters(flags, null, 2, buffer, needed, out _, out uint returned))
            {
                return (null, Marshal.GetLastWin32Error());
            }

            List<LocalPrinterInfo> printers = new();
            int structSize = Marshal.SizeOf<NativeMethods.PrinterInfo2>();
            for (int i = 0; i < returned; i++)
            {
                NativeMethods.PrinterInfo2 info = Marshal.PtrToStructure<NativeMethods.PrinterInfo2>(
                    buffer + (i * structSize));
                string name = Marshal.PtrToStringUni(info.PrinterName) ?? string.Empty;
                (int jobs, int errorJobs) = ReadJobs(name, (int)info.Jobs);
                printers.Add(new LocalPrinterInfo(
                    name,
                    Marshal.PtrToStringUni(info.ShareName),
                    Marshal.PtrToStringUni(info.ServerName),
                    Marshal.PtrToStringUni(info.PortName),
                    Marshal.PtrToStringUni(info.DriverName),
                    (info.Attributes & PrinterAttributeNetwork) != 0,
                    (info.Attributes & PrinterAttributeShared) != 0,
                    info.Status,
                    jobs,
                    errorJobs));
            }

            return (printers, null);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static (int Jobs, int ErrorJobs) ReadJobs(string printerName, int fallbackJobCount)
    {
        if (string.IsNullOrWhiteSpace(printerName) ||
            !NativeMethods.OpenPrinter(printerName, out IntPtr printer, IntPtr.Zero))
        {
            return (fallbackJobCount, 0);
        }

        try
        {
            NativeMethods.EnumJobs(printer, 0, 1024, 1, IntPtr.Zero, 0, out uint needed, out _);
            if (needed == 0)
            {
                return (0, 0);
            }

            IntPtr buffer = Marshal.AllocHGlobal((int)needed);
            try
            {
                if (!NativeMethods.EnumJobs(
                        printer, 0, 1024, 1, buffer, needed, out _, out uint returned))
                {
                    return (fallbackJobCount, 0);
                }

                int errorJobs = 0;
                int structSize = Marshal.SizeOf<NativeMethods.JobInfo1>();
                for (int i = 0; i < returned; i++)
                {
                    NativeMethods.JobInfo1 job = Marshal.PtrToStructure<NativeMethods.JobInfo1>(
                        buffer + (i * structSize));
                    if ((job.Status & JobStatusError) != 0)
                    {
                        errorJobs++;
                    }
                }

                return ((int)returned, errorJobs);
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

    private static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct PrinterInfo2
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

        [StructLayout(LayoutKind.Sequential)]
        public struct JobInfo1
        {
            public uint JobId;
            public IntPtr PrinterName;
            public IntPtr MachineName;
            public IntPtr UserName;
            public IntPtr Document;
            public IntPtr Datatype;
            public IntPtr StatusText;
            public uint Status;
            public uint Priority;
            public uint Position;
            public uint TotalPages;
            public uint PagesPrinted;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
            public ushort[] Submitted;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "OpenSCManagerW",
            ExactSpelling = true, SetLastError = true)]
        public static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint desiredAccess);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "OpenServiceW",
            ExactSpelling = true, SetLastError = true)]
        public static extern IntPtr OpenService(IntPtr scManager, string serviceName, uint desiredAccess);

        [DllImport("advapi32.dll", EntryPoint = "QueryServiceStatusEx",
            ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool QueryServiceStatusEx(
            IntPtr service, int infoLevel, byte[] buffer, uint bufferSize, out uint bytesNeeded);

        [DllImport("advapi32.dll", EntryPoint = "CloseServiceHandle",
            ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseServiceHandle(IntPtr handle);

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

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, EntryPoint = "EnumJobsW",
            ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EnumJobs(
            IntPtr printer, uint firstJob, uint noJobs, uint level, IntPtr buffer,
            uint bufferSize, out uint bytesNeeded, out uint returned);

        [DllImport("winspool.drv", EntryPoint = "ClosePrinter",
            ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ClosePrinter(IntPtr printer);
    }
}
