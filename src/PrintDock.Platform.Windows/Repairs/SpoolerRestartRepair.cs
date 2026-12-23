using System.Runtime.InteropServices;
using PrintDock.Core;
using PrintDock.Core.Contracts;
using PrintDock.Repairs;

namespace PrintDock.Platform.Windows.Repairs;

public enum WindowsServiceState
{
    Unknown,
    Stopped,
    StartPending,
    StopPending,
    Running,
    Paused,
}

public sealed record ServiceOperationResult(
    bool Succeeded, WindowsServiceState State, int? NativeErrorCode);

/// <summary>Seam over the Service Control Manager for fake-service tests.</summary>
public interface IWindowsServiceController
{
    ServiceOperationResult QueryState(string serviceName);

    ServiceOperationResult Start(string serviceName);

    ServiceOperationResult Stop(string serviceName);
}

/// <summary>
/// Restart Print Spooler safely (#13): precondition is evidence-based (the
/// plan is only proposed when diagnostics implicate the spooler), before
/// state is captured, restart goes through the SCM API with bounded waits,
/// no registry is touched, and verification queries the final state plus a
/// printing-subsystem sanity check.
/// </summary>
public sealed class SpoolerRestartRepair : IRepairAction
{
    public const string ServiceName = "Spooler";

    private readonly IWindowsServiceController _controller;
    private readonly Func<CancellationToken, Task<bool>>? _sanityCheck;
    private readonly TimeSpan _waitTimeout;
    private readonly TimeSpan _pollInterval;

    public SpoolerRestartRepair(
        IWindowsServiceController controller,
        Func<CancellationToken, Task<bool>>? sanityCheck = null,
        TimeSpan? waitTimeout = null,
        TimeSpan? pollInterval = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _sanityCheck = sanityCheck;
        _waitTimeout = waitTimeout ?? TimeSpan.FromSeconds(20);
        _pollInterval = pollInterval ?? TimeSpan.FromMilliseconds(250);
    }

    public RepairPlan Plan { get; } = new(
        new RepairId("WIN.SPOOLER.RESTART"),
        "Khởi động lại Print Spooler",
        PlatformKind.Windows,
        PrivilegeRequirement.Elevated,
        new[]
        {
            "Dịch vụ Print Spooler tồn tại trên máy.",
            "Chẩn đoán cho thấy spooler dừng hoặc không phản hồi.",
        },
        new[]
        {
            "Dừng Print Spooler nếu đang chạy, rồi khởi động lại.",
            "Không chạm registry, không xoá máy in hay hàng đợi.",
        },
        new[]
        {
            "Print Spooler báo trạng thái Running sau khi sửa.",
            "Kiểm tra nhanh hệ thống in đọc được danh sách máy in.",
        },
        "Khởi động lại spooler là thao tác đảo ngược được; trạng thái trước được ghi log.",
        RepairRiskLevel.L1Reversible,
        "Evidence chẩn đoán: spooler không ở trạng thái Running lành mạnh.");

    public Task<PreconditionCheck> CheckPreconditionsAsync(CancellationToken cancellationToken)
    {
        ServiceOperationResult query = _controller.QueryState(ServiceName);
        bool exists = query.NativeErrorCode != 1060; // ERROR_SERVICE_DOES_NOT_EXIST
        return Task.FromResult(new PreconditionCheck(
            exists,
            exists
                ? $"Spooler state is {query.State}."
                : "Print Spooler service does not exist on this machine.",
            new[]
            {
                new Evidence("spooler.state", "Spooler state before repair",
                    query.State.ToString(), DateTimeOffset.UtcNow),
            }));
    }

    public async Task<RepairOutcome> ExecuteAsync(CancellationToken cancellationToken)
    {
        ServiceOperationResult before = _controller.QueryState(ServiceName);
        string beforeRef = before.State.ToString();

        if (before.State == WindowsServiceState.Running ||
            before.State == WindowsServiceState.Paused)
        {
            ServiceOperationResult stop = _controller.Stop(ServiceName);
            if (!stop.Succeeded && stop.NativeErrorCode != 1062) // not started
            {
                return Failure("Could not stop Print Spooler.", stop, beforeRef);
            }

            if (!await WaitForStateAsync(WindowsServiceState.Stopped, cancellationToken)
                    .ConfigureAwait(false))
            {
                return Failure(
                    "Print Spooler did not stop within the timeout.",
                    _controller.QueryState(ServiceName), beforeRef);
            }
        }

        ServiceOperationResult start = _controller.Start(ServiceName);
        if (!start.Succeeded && start.NativeErrorCode != 1056) // already running
        {
            return Failure("Could not start Print Spooler.", start, beforeRef);
        }

        bool running = await WaitForStateAsync(WindowsServiceState.Running, cancellationToken)
            .ConfigureAwait(false);
        ServiceOperationResult after = _controller.QueryState(ServiceName);
        return new RepairOutcome(
            running,
            false,
            running
                ? "Print Spooler restarted and is running."
                : "Print Spooler did not reach Running within the timeout.",
            running
                ? null
                : new SystemError("scm", "restart-spooler", after.NativeErrorCode,
                    "SPOOLER_NOT_RUNNING", "Print Spooler is not running after restart."),
            Array.Empty<Evidence>(),
            beforeRef,
            after.State.ToString());
    }

    public async Task<VerificationOutcome> VerifyAsync(CancellationToken cancellationToken)
    {
        ServiceOperationResult query = _controller.QueryState(ServiceName);
        bool running = query.State == WindowsServiceState.Running;
        bool sanity = _sanityCheck is null ||
                      await _sanityCheck(cancellationToken).ConfigureAwait(false);
        return new VerificationOutcome(
            running && sanity,
            running
                ? sanity ? "Spooler running; printing subsystem readable."
                    : "Spooler running but printing subsystem sanity check failed."
                : $"Spooler state is {query.State}.",
            new[]
            {
                new Evidence("spooler.state.after", "Spooler state after repair",
                    query.State.ToString(), DateTimeOffset.UtcNow),
            });
    }

    private async Task<bool> WaitForStateAsync(
        WindowsServiceState desired, CancellationToken cancellationToken)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + _waitTimeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_controller.QueryState(ServiceName).State == desired)
            {
                return true;
            }

            await Task.Delay(_pollInterval, cancellationToken).ConfigureAwait(false);
        }

        return _controller.QueryState(ServiceName).State == desired;
    }

    private static RepairOutcome Failure(
        string summary, ServiceOperationResult result, string beforeRef) =>
        new(
            false, false, summary,
            new SystemError("scm", "restart-spooler", result.NativeErrorCode,
                "SCM_OPERATION_FAILED", summary),
            Array.Empty<Evidence>(), beforeRef, result.State.ToString());
}

/// <summary>Real SCM controller. No shell, no registry.</summary>
public sealed class ScmServiceController : IWindowsServiceController
{
    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceStart = 0x0010;
    private const uint ServiceStop = 0x0020;
    private const uint ServiceControlStop = 0x00000001;

    public ServiceOperationResult QueryState(string serviceName) =>
        WithService(serviceName, ServiceQueryStatus, service =>
        {
            ServiceStatus status = default;
            return NativeMethods.QueryServiceStatus(service, ref status)
                ? new ServiceOperationResult(true, MapState(status.CurrentState), null)
                : Failure();
        });

    public ServiceOperationResult Start(string serviceName) =>
        WithService(serviceName, ServiceStart | ServiceQueryStatus, service =>
            NativeMethods.StartService(service, 0, IntPtr.Zero)
                ? QueryStateLocked(service)
                : Failure());

    public ServiceOperationResult Stop(string serviceName) =>
        WithService(serviceName, ServiceStop | ServiceQueryStatus, service =>
        {
            ServiceStatus status = default;
            return NativeMethods.ControlService(service, ServiceControlStop, ref status)
                ? new ServiceOperationResult(true, MapState(status.CurrentState), null)
                : Failure();
        });

    private static ServiceOperationResult QueryStateLocked(IntPtr service)
    {
        ServiceStatus status = default;
        return NativeMethods.QueryServiceStatus(service, ref status)
            ? new ServiceOperationResult(true, MapState(status.CurrentState), null)
            : Failure();
    }

    private static ServiceOperationResult WithService(
        string serviceName, uint access, Func<IntPtr, ServiceOperationResult> operation)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new ServiceOperationResult(false, WindowsServiceState.Unknown, 50);
        }

        IntPtr manager = NativeMethods.OpenSCManager(null, null, ScManagerConnect);
        if (manager == IntPtr.Zero)
        {
            return Failure();
        }

        try
        {
            IntPtr service = NativeMethods.OpenService(manager, serviceName, access);
            if (service == IntPtr.Zero)
            {
                return Failure();
            }

            try
            {
                return operation(service);
            }
            finally
            {
                NativeMethods.CloseServiceHandle(service);
            }
        }
        finally
        {
            NativeMethods.CloseServiceHandle(manager);
        }
    }

    private static ServiceOperationResult Failure() =>
        new(false, WindowsServiceState.Unknown, Marshal.GetLastWin32Error());

    private static WindowsServiceState MapState(uint state) => state switch
    {
        1 => WindowsServiceState.Stopped,
        2 => WindowsServiceState.StartPending,
        3 => WindowsServiceState.StopPending,
        4 => WindowsServiceState.Running,
        7 => WindowsServiceState.Paused,
        _ => WindowsServiceState.Unknown,
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
    }

    private static class NativeMethods
    {
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        public static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint desiredAccess);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        public static extern IntPtr OpenService(IntPtr manager, string serviceName, uint desiredAccess);

        [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool QueryServiceStatus(IntPtr service, ref ServiceStatus status);

        [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool StartService(IntPtr service, uint argc, IntPtr argv);

        [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ControlService(IntPtr service, uint control, ref ServiceStatus status);

        [DllImport("advapi32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseServiceHandle(IntPtr handle);
    }
}
