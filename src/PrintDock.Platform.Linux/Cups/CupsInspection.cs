using System.Text.RegularExpressions;
using PrintDock.Core.Capabilities;
using PrintDock.Core.Contracts;
using PrintDock.Platform.Linux.Processes;

namespace PrintDock.Platform.Linux.Cups;

/// <summary>Raw CUPS state. CupsAvailable false means lpstat/scheduler missing.</summary>
public sealed record RawCupsState(
    bool CupsAvailable,
    bool? SchedulerRunning,
    IReadOnlyList<CupsQueueInfo>? Queues,
    string? DefaultQueue,
    string? Detail);

public interface ICupsSource
{
    Task<RawCupsState> ReadAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Parser for lpstat output (the safe-process-adapter path; no suitable
/// managed libcups binding exists in-box). Parses only stable leading tokens,
/// never localized free text beyond the documented status phrases, and
/// redacts credentials embedded in device URIs.
/// </summary>
public static partial class CupsLpstatParser
{
    public static RawCupsState Parse(
        string schedulerOutput,
        string printersOutput,
        string devicesOutput,
        string acceptingOutput,
        string jobsOutput)
    {
        bool? schedulerRunning = schedulerOutput.Contains("scheduler is running", StringComparison.OrdinalIgnoreCase)
            ? true
            : schedulerOutput.Contains("scheduler is not running", StringComparison.OrdinalIgnoreCase)
                ? false
                : null;

        Dictionary<string, string> devices = new(StringComparer.Ordinal);
        foreach (string line in Lines(devicesOutput))
        {
            // device for NAME: URI
            Match match = DeviceLine().Match(line);
            if (match.Success)
            {
                devices[match.Groups[1].Value] = RedactUri(match.Groups[2].Value.Trim());
            }
        }

        HashSet<string> accepting = new(StringComparer.Ordinal);
        HashSet<string> notAccepting = new(StringComparer.Ordinal);
        foreach (string line in Lines(acceptingOutput))
        {
            string name = FirstToken(line);
            if (line.Contains("not accepting", StringComparison.OrdinalIgnoreCase))
            {
                notAccepting.Add(name);
            }
            else if (line.Contains("accepting", StringComparison.OrdinalIgnoreCase))
            {
                accepting.Add(name);
            }
        }

        Dictionary<string, int> jobs = new(StringComparer.Ordinal);
        foreach (string line in Lines(jobsOutput))
        {
            // NAME-123 user size date...
            string token = FirstToken(line);
            int dash = token.LastIndexOf('-');
            if (dash > 0 && int.TryParse(token[(dash + 1)..], out _))
            {
                string queue = token[..dash];
                jobs[queue] = jobs.GetValueOrDefault(queue) + 1;
            }
        }

        string? defaultQueue = null;
        List<CupsQueueInfo> queues = new();
        foreach (string line in Lines(printersOutput))
        {
            if (line.StartsWith("system default destination:", StringComparison.OrdinalIgnoreCase))
            {
                defaultQueue = line["system default destination:".Length..].Trim();
                continue;
            }

            Match match = PrinterLine().Match(line);
            if (!match.Success)
            {
                continue;
            }

            string name = match.Groups[1].Value;
            string rest = match.Groups[2].Value;
            bool enabled = !rest.Contains("disabled", StringComparison.OrdinalIgnoreCase);
            string state = rest.Contains("now printing", StringComparison.OrdinalIgnoreCase)
                ? "printing"
                : rest.Contains("disabled", StringComparison.OrdinalIgnoreCase)
                    ? "disabled"
                    : rest.Contains("idle", StringComparison.OrdinalIgnoreCase)
                        ? "idle"
                        : "unknown";
            queues.Add(new CupsQueueInfo(
                name,
                enabled,
                accepting.Contains(name) && !notAccepting.Contains(name),
                state,
                devices.GetValueOrDefault(name),
                false,
                jobs.GetValueOrDefault(name)));
        }

        if (defaultQueue is not null)
        {
            queues = queues
                .Select(q => q.Name == defaultQueue ? q with { IsDefault = true } : q)
                .ToList();
        }

        return new RawCupsState(true, schedulerRunning, queues, defaultQueue, null);
    }

    public static string RedactUri(string uri) =>
        UriUserInfo().Replace(uri, "$1***@");

    private static IEnumerable<string> Lines(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string FirstToken(string line) =>
        line.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;

    [GeneratedRegex(@"^device for (\S+):\s*(.+)$")]
    private static partial Regex DeviceLine();

    [GeneratedRegex(@"^printer (\S+)\s+(.+)$")]
    private static partial Regex PrinterLine();

    [GeneratedRegex(@"(://)[^/@\s]+@")]
    private static partial Regex UriUserInfo();
}

/// <summary>
/// Pure mapper: PRINT.SERVICE_STATUS, PRINT.INVENTORY,
/// LINUX.CUPS.QUEUE_STATE, PRINT.QUEUE. CUPS unavailable is distinct from
/// queue missing; a disabled queue is structured evidence.
/// </summary>
public static class CupsMapper
{
    public static (IReadOnlyList<DiagnosticResult> Results, CupsSnapshot Snapshot) Map(
        RawCupsState raw,
        Guid correlationId,
        DateTimeOffset observedAtUtc,
        TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(raw);
        IReadOnlyList<CupsQueueInfo> queues = raw.Queues ?? Array.Empty<CupsQueueInfo>();

        DiagnosticResult Make(
            string id, DiagnosticStatus status, string summary,
            IReadOnlyList<Evidence> evidence, SystemError? error = null) =>
            new(new DiagnosticId(id), status, summary, evidence, error,
                observedAtUtc, duration, correlationId);

        Evidence Ev(string key, string summary, string value) => new(key, summary, value, observedAtUtc);

        List<DiagnosticResult> results = new();
        if (!raw.CupsAvailable)
        {
            results.Add(Make(
                "PRINT.SERVICE_STATUS", DiagnosticStatus.Unavailable,
                "CUPS is not available on this system.",
                new[] { Ev("cups.scheduler", "CUPS scheduler", raw.Detail ?? "unavailable") }));
            results.Add(Make(
                "PRINT.INVENTORY", DiagnosticStatus.Unsupported,
                "Queue inventory needs CUPS on this platform.", Array.Empty<Evidence>()));
            results.Add(Make(
                "LINUX.CUPS.QUEUE_STATE", DiagnosticStatus.Unsupported,
                "Queue state needs CUPS on this platform.", Array.Empty<Evidence>()));
            return (results, new CupsSnapshot(null, queues, raw.DefaultQueue));
        }

        results.Add(raw.SchedulerRunning switch
        {
            true => Make(
                "PRINT.SERVICE_STATUS", DiagnosticStatus.Pass, "CUPS scheduler is running.",
                new[] { Ev("cups.scheduler", "CUPS scheduler", "running") }),
            false => Make(
                "PRINT.SERVICE_STATUS", DiagnosticStatus.Fail, "CUPS scheduler is not running.",
                new[] { Ev("cups.scheduler", "CUPS scheduler", "stopped") },
                new SystemError("cups", "scheduler-status", null, "CUPS_SCHEDULER_STOPPED",
                    "CUPS scheduler is not running.")),
            _ => Make(
                "PRINT.SERVICE_STATUS", DiagnosticStatus.Warning,
                "CUPS scheduler state could not be determined.",
                new[] { Ev("cups.scheduler", "CUPS scheduler", "unknown") }),
        });

        if (raw.Queues is null)
        {
            results.Add(Make(
                "PRINT.INVENTORY", DiagnosticStatus.Unknown,
                "CUPS queue inventory could not be read.", Array.Empty<Evidence>()));
            results.Add(Make(
                "LINUX.CUPS.QUEUE_STATE", DiagnosticStatus.Unknown,
                "CUPS queue state could not be read.", Array.Empty<Evidence>()));
        }
        else
        {
            results.Add(Make(
                "PRINT.INVENTORY", DiagnosticStatus.Pass,
                $"{queues.Count} CUPS queue(s) configured.",
                new[]
                {
                    Ev("cups.queues", "Queue names", string.Join(", ", queues.Take(20).Select(q => q.Name))),
                    Ev("cups.default_queue", "Default queue", raw.DefaultQueue ?? "none"),
                    Ev("cups.devices", "Device URIs (redacted)",
                        string.Join(", ", queues.Take(20)
                            .Select(q => $"{q.Name}={q.DeviceUri ?? "unknown"}"))),
                }));

            CupsQueueInfo[] disabled = queues.Where(q => !q.Enabled || !q.Accepting).ToArray();
            results.Add(disabled.Length == 0
                ? Make(
                    "LINUX.CUPS.QUEUE_STATE", DiagnosticStatus.Pass,
                    "All CUPS queues are enabled and accepting jobs.",
                    new[] { Ev("cups.queue", "Queue state", "enabled") })
                : Make(
                    "LINUX.CUPS.QUEUE_STATE", DiagnosticStatus.Fail,
                    "One or more CUPS queues are disabled or not accepting jobs.",
                    new[]
                    {
                        Ev("cups.queue", "Disabled queues",
                            string.Join(", ", disabled.Select(q => q.Name))),
                    },
                    new SystemError("cups", "get-queue", null, "CUPS_QUEUE_DISABLED",
                        "A CUPS queue is disabled or not accepting jobs.")));

            int jobs = queues.Sum(q => q.JobCount);
            results.Add(Make(
                "PRINT.QUEUE",
                jobs > 0 && disabled.Length > 0 ? DiagnosticStatus.Warning : DiagnosticStatus.Pass,
                jobs > 0 && disabled.Length > 0
                    ? "Jobs are queued on a disabled queue."
                    : "No stuck queue state observed.",
                new[] { Ev("queue.jobs", "Queued jobs", jobs.ToString()) }));
        }

        return (results, new CupsSnapshot(raw.SchedulerRunning, queues, raw.DefaultQueue));
    }
}

/// <summary>Read-only CUPS inspector over the safe process adapter.</summary>
public sealed class CupsInspector : ICupsInspector
{
    private readonly ICupsSource _source;
    private readonly TimeProvider _timeProvider;

    public CupsInspector(ICupsSource source, TimeProvider? timeProvider = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<(IReadOnlyList<DiagnosticResult> Results, CupsSnapshot? Snapshot)> InspectAsync(
        Guid correlationId,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset observedAt = _timeProvider.GetUtcNow();
        long start = _timeProvider.GetTimestamp();

        if (!OperatingSystem.IsLinux())
        {
            DiagnosticResult unsupported = new(
                new DiagnosticId("PRINT.SERVICE_STATUS"),
                DiagnosticStatus.Unsupported,
                "CUPS inspection is not applicable on this platform.",
                Array.Empty<Evidence>(), null, observedAt,
                _timeProvider.GetElapsedTime(start), correlationId);
            return (new[] { unsupported }, null);
        }

        RawCupsState raw = await _source.ReadAsync(cancellationToken).ConfigureAwait(false);
        (IReadOnlyList<DiagnosticResult> results, CupsSnapshot snapshot) = CupsMapper.Map(
            raw, correlationId, observedAt, _timeProvider.GetElapsedTime(start));
        return (results, snapshot);
    }
}

/// <summary>lpstat source through the safe process adapter; arguments are fixed.</summary>
public sealed class LpstatCupsSource : ICupsSource
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(5);
    private readonly IProcessRunner _runner;

    public LpstatCupsSource(IProcessRunner runner) =>
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));

    public async Task<RawCupsState> ReadAsync(CancellationToken cancellationToken)
    {
        ProcessRunResult scheduler = await _runner
            .RunAsync("lpstat", new[] { "-r" }, CommandTimeout, cancellationToken)
            .ConfigureAwait(false);
        if (scheduler.ExitCode == -1 && !scheduler.TimedOut)
        {
            return new RawCupsState(false, null, null, null, "lpstat not found");
        }

        ProcessRunResult printers = await _runner
            .RunAsync("lpstat", new[] { "-p", "-d" }, CommandTimeout, cancellationToken)
            .ConfigureAwait(false);
        ProcessRunResult devices = await _runner
            .RunAsync("lpstat", new[] { "-v" }, CommandTimeout, cancellationToken)
            .ConfigureAwait(false);
        ProcessRunResult accepting = await _runner
            .RunAsync("lpstat", new[] { "-a" }, CommandTimeout, cancellationToken)
            .ConfigureAwait(false);
        ProcessRunResult jobs = await _runner
            .RunAsync("lpstat", new[] { "-o" }, CommandTimeout, cancellationToken)
            .ConfigureAwait(false);

        return CupsLpstatParser.Parse(
            scheduler.StandardOutput,
            printers.StandardOutput,
            devices.StandardOutput,
            accepting.StandardOutput,
            jobs.StandardOutput);
    }
}
