using System.Runtime.InteropServices;
using PrintDock.Core;
using PrintDock.Core.Contracts;
using PrintDock.Core.Targets;
using PrintDock.Repairs;

namespace PrintDock.Platform.Windows.Repairs;

public enum PrinterConnectionState
{
    Missing,
    Healthy,
    Stale,
}

public sealed record ConnectionOperationResult(
    bool Succeeded, PrinterConnectionState State, int? NativeErrorCode);

/// <summary>Seam over winspool connection APIs for fake tests.</summary>
public interface IPrinterConnectionController
{
    ConnectionOperationResult Query(string uncPath);

    ConnectionOperationResult Delete(string uncPath);

    ConnectionOperationResult Add(string uncPath);
}

/// <summary>
/// Remove a stale shared-printer connection, reconnect and verify (#14).
/// Exact target only: never deletes other printers, driver packages or
/// queues, and never changes the default printer. A healthy connection is
/// not destroyed (precondition blocks with an explanation); remove-success
/// plus reconnect-failure is Partial, never Success.
/// </summary>
public sealed class StaleConnectionRepair : IRepairAction
{
    private readonly IPrinterConnectionController _controller;
    private readonly SmbPrinterTarget _target;

    public StaleConnectionRepair(IPrinterConnectionController controller, SmbPrinterTarget target)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _target = target ?? throw new ArgumentNullException(nameof(target));
        Plan = new RepairPlan(
            new RepairId("WIN.CONNECTION.RECONNECT"),
            $"Kết nối lại máy in chia sẻ {_target.ToUncPath()}",
            PlatformKind.Windows,
            PrivilegeRequirement.None,
            new[]
            {
                "Máy chủ và tên chia sẻ đã được kiểm chứng.",
                "Có evidence chẩn đoán về kết nối hiện tại.",
                "Kết nối hiện tại không ở trạng thái lành mạnh.",
            },
            new[]
            {
                $"Chỉ xoá đúng kết nối {_target.ToUncPath()} nếu đang stale, rồi kết nối lại.",
                "Không xoá máy in khác, driver package hay hàng đợi của máy in khác.",
                "Không đổi máy in mặc định.",
            },
            new[]
            {
                "Kết nối tới đúng chia sẻ mở được sau khi sửa.",
            },
            "Snapshot trạng thái kết nối trước được ghi log; có thể kết nối lại thủ công tới cùng UNC.",
            RepairRiskLevel.L2StateMutation,
            "Evidence chẩn đoán: kết nối chia sẻ stale/xung đột hoặc chưa tồn tại.");
    }

    public RepairPlan Plan { get; }

    public Task<PreconditionCheck> CheckPreconditionsAsync(CancellationToken cancellationToken)
    {
        ConnectionOperationResult query = _controller.Query(_target.ToUncPath());
        bool healthy = query.State == PrinterConnectionState.Healthy;
        return Task.FromResult(new PreconditionCheck(
            !healthy,
            healthy
                ? "Existing connection is healthy; it will not be destroyed."
                : $"Connection state is {query.State}; reconnect is appropriate.",
            new[]
            {
                new Evidence("connection.state.before", "Connection state before repair",
                    query.State.ToString(), DateTimeOffset.UtcNow),
                new Evidence("connection.target", "Connection target",
                    _target.ToUncPath(), DateTimeOffset.UtcNow),
            }));
    }

    public Task<RepairOutcome> ExecuteAsync(CancellationToken cancellationToken)
    {
        string unc = _target.ToUncPath();
        ConnectionOperationResult before = _controller.Query(unc);
        string beforeRef = before.State.ToString();

        if (before.State == PrinterConnectionState.Stale)
        {
            ConnectionOperationResult delete = _controller.Delete(unc);
            if (!delete.Succeeded)
            {
                return Task.FromResult(new RepairOutcome(
                    false, false,
                    "Could not remove the stale connection.",
                    Error("delete-connection", delete),
                    Array.Empty<Evidence>(), beforeRef, delete.State.ToString()));
            }
        }

        ConnectionOperationResult add = _controller.Add(unc);
        if (!add.Succeeded)
        {
            bool removedFirst = before.State == PrinterConnectionState.Stale;
            return Task.FromResult(new RepairOutcome(
                false, removedFirst,
                removedFirst
                    ? "Stale connection removed but reconnect failed."
                    : "Could not connect to the shared printer.",
                Error("add-connection", add),
                Array.Empty<Evidence>(), beforeRef, add.State.ToString()));
        }

        return Task.FromResult(new RepairOutcome(
            true, false,
            before.State == PrinterConnectionState.Stale
                ? "Stale connection removed and reconnected."
                : "Connected to the shared printer.",
            null, Array.Empty<Evidence>(), beforeRef, add.State.ToString()));
    }

    public Task<VerificationOutcome> VerifyAsync(CancellationToken cancellationToken)
    {
        ConnectionOperationResult query = _controller.Query(_target.ToUncPath());
        return Task.FromResult(new VerificationOutcome(
            query.State == PrinterConnectionState.Healthy,
            $"Connection state after repair is {query.State}.",
            new[]
            {
                new Evidence("connection.state.after", "Connection state after repair",
                    query.State.ToString(), DateTimeOffset.UtcNow),
            }));
    }

    private static SystemError Error(string operation, ConnectionOperationResult result) =>
        new("winspool", operation, result.NativeErrorCode,
            "CONNECTION_OPERATION_FAILED", "Printer connection operation failed.");
}

/// <summary>Real winspool controller. Exact UNC only; no shell.</summary>
public sealed class WinspoolConnectionController : IPrinterConnectionController
{
    public ConnectionOperationResult Query(string uncPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new ConnectionOperationResult(false, PrinterConnectionState.Missing, 50);
        }

        if (!NativeMethods.OpenPrinter(uncPath, out IntPtr handle, IntPtr.Zero))
        {
            int error = Marshal.GetLastWin32Error();
            PrinterConnectionState state = error is 1801 or 67 or 53
                ? PrinterConnectionState.Missing
                : PrinterConnectionState.Stale;
            return new ConnectionOperationResult(false, state, error);
        }

        NativeMethods.ClosePrinter(handle);
        return new ConnectionOperationResult(true, PrinterConnectionState.Healthy, null);
    }

    public ConnectionOperationResult Delete(string uncPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new ConnectionOperationResult(false, PrinterConnectionState.Stale, 50);
        }

        return NativeMethods.DeletePrinterConnection(uncPath)
            ? new ConnectionOperationResult(true, PrinterConnectionState.Missing, null)
            : new ConnectionOperationResult(false, PrinterConnectionState.Stale, Marshal.GetLastWin32Error());
    }

    public ConnectionOperationResult Add(string uncPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new ConnectionOperationResult(false, PrinterConnectionState.Missing, 50);
        }

        return NativeMethods.AddPrinterConnection(uncPath)
            ? Query(uncPath)
            : new ConnectionOperationResult(false, PrinterConnectionState.Missing, Marshal.GetLastWin32Error());
    }

    private static class NativeMethods
    {
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool OpenPrinter(string printerName, out IntPtr handle, IntPtr defaults);

        [DllImport("winspool.drv", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ClosePrinter(IntPtr handle);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeletePrinterConnection(string name);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AddPrinterConnection(string name);
    }
}
