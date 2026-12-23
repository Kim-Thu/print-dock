using System.Text.RegularExpressions;
using PrintDock.Core;
using PrintDock.Core.Capabilities;
using PrintDock.Core.Contracts;
using PrintDock.Platform.Linux.Processes;
using PrintDock.Repairs;

namespace PrintDock.Platform.Linux.Repairs;

public sealed record CupsRepairOperationResult(bool Succeeded, string Detail);

/// <summary>Seam over systemctl/cupsenable/cupsaccept for fake tests.</summary>
public interface ICupsRepairController
{
    Task<CupsRepairOperationResult> RestartSchedulerAsync(CancellationToken cancellationToken);

    Task<CupsRepairOperationResult> EnableQueueAsync(
        string queueName, CancellationToken cancellationToken);

    Task<CupsRepairOperationResult> AcceptQueueAsync(
        string queueName, CancellationToken cancellationToken);
}

/// <summary>
/// Restart CUPS only when diagnostics show the scheduler stopped (#22).
/// Exact action via the elevated helper (pkexec); the app never runs as
/// root and global CUPS config is never rewritten.
/// </summary>
public sealed class CupsRestartRepair : IRepairAction
{
    private readonly ICupsRepairController _controller;
    private readonly ICupsInspector _inspector;

    public CupsRestartRepair(ICupsRepairController controller, ICupsInspector inspector)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _inspector = inspector ?? throw new ArgumentNullException(nameof(inspector));
    }

    public RepairPlan Plan { get; } = new(
        new RepairId("LINUX.CUPS.RESTART"),
        "Khởi động lại CUPS",
        PlatformKind.Linux,
        PrivilegeRequirement.Elevated,
        new[] { "Chẩn đoán cho thấy CUPS scheduler không chạy." },
        new[]
        {
            "Khởi động lại dịch vụ CUPS (systemctl restart cups).",
            "Không sửa cấu hình CUPS toàn cục, không xoá queue nào.",
        },
        new[] { "CUPS scheduler báo đang chạy sau khi sửa." },
        "Khởi động lại CUPS là thao tác đảo ngược được; trạng thái trước được ghi log.",
        RepairRiskLevel.L1Reversible,
        "Evidence chẩn đoán: CUPS scheduler stopped.");

    public async Task<PreconditionCheck> CheckPreconditionsAsync(CancellationToken cancellationToken)
    {
        (IReadOnlyList<DiagnosticResult> results, CupsSnapshot? snapshot) = await _inspector
            .InspectAsync(Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
        bool available = results.Any(r =>
            r.Id.Value == "PRINT.SERVICE_STATUS" &&
            r.Status != DiagnosticStatus.Unavailable);
        return new PreconditionCheck(
            available,
            available ? "CUPS is installed; restart is appropriate."
                : "CUPS is not available on this system; restart cannot help.",
            new[]
            {
                new Evidence("cups.scheduler.before", "CUPS scheduler before repair",
                    snapshot?.SchedulerRunning?.ToString() ?? "unknown", DateTimeOffset.UtcNow),
            });
    }

    public async Task<RepairOutcome> ExecuteAsync(CancellationToken cancellationToken)
    {
        CupsRepairOperationResult result = await _controller
            .RestartSchedulerAsync(cancellationToken).ConfigureAwait(false);
        return new RepairOutcome(
            result.Succeeded, false,
            result.Succeeded ? "CUPS restarted." : "Could not restart CUPS.",
            result.Succeeded
                ? null
                : new SystemError("systemd", "restart-cups", null,
                    "CUPS_RESTART_FAILED", result.Detail),
            Array.Empty<Evidence>(), "stopped", result.Succeeded ? "running" : "unknown");
    }

    public async Task<VerificationOutcome> VerifyAsync(CancellationToken cancellationToken)
    {
        (_, CupsSnapshot? snapshot) = await _inspector
            .InspectAsync(Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
        bool running = snapshot?.SchedulerRunning == true;
        return new VerificationOutcome(
            running,
            running ? "CUPS scheduler is running." : "CUPS scheduler is still not running.",
            new[]
            {
                new Evidence("cups.scheduler.after", "CUPS scheduler after repair",
                    snapshot?.SchedulerRunning?.ToString() ?? "unknown", DateTimeOffset.UtcNow),
            });
    }
}

/// <summary>
/// Enable/resume one exact stopped queue (#22). Healthy queues are not
/// recreated; unrelated queues are never touched; queue settings are
/// snapshotted into evidence before mutation.
/// </summary>
public sealed partial class CupsQueueEnableRepair : IRepairAction
{
    private readonly ICupsRepairController _controller;
    private readonly ICupsInspector _inspector;
    private readonly string _queueName;

    public CupsQueueEnableRepair(
        ICupsRepairController controller, ICupsInspector inspector, string queueName)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _inspector = inspector ?? throw new ArgumentNullException(nameof(inspector));
        if (!QueueNamePattern().IsMatch(queueName ?? string.Empty))
        {
            throw new ArgumentException("Invalid CUPS queue name.", nameof(queueName));
        }

        _queueName = queueName!;
        Plan = new RepairPlan(
            new RepairId("LINUX.CUPS.QUEUE_ENABLE"),
            $"Bật lại hàng đợi in {_queueName}",
            PlatformKind.Linux,
            PrivilegeRequirement.Elevated,
            new[]
            {
                $"Queue {_queueName} tồn tại và đang disabled hoặc không nhận job.",
            },
            new[]
            {
                $"Chỉ bật đúng queue {_queueName} (cupsenable + cupsaccept).",
                "Không xoá/tạo lại queue, không chạm queue khác, không sửa cấu hình toàn cục.",
            },
            new[]
            {
                $"Queue {_queueName} enabled và accepting sau khi sửa.",
            },
            "Có thể disable lại queue; snapshot trạng thái trước được ghi log.",
            RepairRiskLevel.L1Reversible,
            "Evidence chẩn đoán: queue disabled/not accepting.");
    }

    public RepairPlan Plan { get; }

    public IReadOnlyList<string> ElevatedArguments => new[] { _queueName };

    public async Task<PreconditionCheck> CheckPreconditionsAsync(CancellationToken cancellationToken)
    {
        CupsQueueInfo? queue = await FindQueueAsync(cancellationToken).ConfigureAwait(false);
        bool needsRepair = queue is not null && (!queue.Enabled || !queue.Accepting);
        return new PreconditionCheck(
            needsRepair,
            queue is null
                ? $"Queue {_queueName} does not exist."
                : needsRepair
                    ? $"Queue {_queueName} is disabled or not accepting."
                    : $"Queue {_queueName} is healthy; it will not be recreated.",
            SnapshotEvidence(queue));
    }

    public async Task<RepairOutcome> ExecuteAsync(CancellationToken cancellationToken)
    {
        CupsQueueInfo? before = await FindQueueAsync(cancellationToken).ConfigureAwait(false);
        CupsRepairOperationResult enable = await _controller
            .EnableQueueAsync(_queueName, cancellationToken).ConfigureAwait(false);
        if (!enable.Succeeded)
        {
            return new RepairOutcome(
                false, false, $"Could not enable queue {_queueName}.",
                new SystemError("cups", "cupsenable", null, "CUPS_ENABLE_FAILED", enable.Detail),
                SnapshotEvidence(before), before?.State, "unknown");
        }

        CupsRepairOperationResult accept = await _controller
            .AcceptQueueAsync(_queueName, cancellationToken).ConfigureAwait(false);
        return new RepairOutcome(
            accept.Succeeded, !accept.Succeeded,
            accept.Succeeded
                ? $"Queue {_queueName} enabled and accepting."
                : $"Queue {_queueName} enabled but not accepting jobs.",
            accept.Succeeded
                ? null
                : new SystemError("cups", "cupsaccept", null, "CUPS_ACCEPT_FAILED", accept.Detail),
            SnapshotEvidence(before), before?.State, accept.Succeeded ? "enabled" : "partial");
    }

    public async Task<VerificationOutcome> VerifyAsync(CancellationToken cancellationToken)
    {
        CupsQueueInfo? queue = await FindQueueAsync(cancellationToken).ConfigureAwait(false);
        bool healthy = queue is not null && queue.Enabled && queue.Accepting;
        return new VerificationOutcome(
            healthy,
            healthy
                ? $"Queue {_queueName} is enabled and accepting."
                : $"Queue {_queueName} is still not healthy.",
            SnapshotEvidence(queue));
    }

    private async Task<CupsQueueInfo?> FindQueueAsync(CancellationToken cancellationToken)
    {
        (_, CupsSnapshot? snapshot) = await _inspector
            .InspectAsync(Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
        return snapshot?.Queues.FirstOrDefault(q =>
            string.Equals(q.Name, _queueName, StringComparison.Ordinal));
    }

    private static IReadOnlyList<Evidence> SnapshotEvidence(CupsQueueInfo? queue) =>
        queue is null
            ? Array.Empty<Evidence>()
            : new[]
            {
                new Evidence("cups.queue.snapshot", "Queue snapshot",
                    $"name={queue.Name} enabled={queue.Enabled} accepting={queue.Accepting} " +
                    $"state={queue.State} device={queue.DeviceUri ?? "unknown"} jobs={queue.JobCount}",
                    DateTimeOffset.UtcNow),
            };

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,64}$")]
    private static partial Regex QueueNamePattern();
}

/// <summary>Real controller through the safe process adapter: fixed
/// executables, exact-target argument, no shell.</summary>
public sealed class SafeCupsRepairController : ICupsRepairController
{
    private readonly IProcessRunner _runner;

    public SafeCupsRepairController(IProcessRunner runner) =>
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));

    public Task<CupsRepairOperationResult> RestartSchedulerAsync(CancellationToken cancellationToken) =>
        RunAsync("systemctl", new[] { "restart", "cups" }, cancellationToken);

    public Task<CupsRepairOperationResult> EnableQueueAsync(
        string queueName, CancellationToken cancellationToken) =>
        RunAsync("cupsenable", new[] { queueName }, cancellationToken);

    public Task<CupsRepairOperationResult> AcceptQueueAsync(
        string queueName, CancellationToken cancellationToken) =>
        RunAsync("cupsaccept", new[] { queueName }, cancellationToken);

    private async Task<CupsRepairOperationResult> RunAsync(
        string executable, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        ProcessRunResult result = await _runner.RunAsync(
            executable, arguments, TimeSpan.FromSeconds(30), cancellationToken)
            .ConfigureAwait(false);
        return new CupsRepairOperationResult(
            result.ExitCode == 0,
            result.ExitCode == 0 ? "ok" : $"{executable} exited {result.ExitCode}.");
    }
}
