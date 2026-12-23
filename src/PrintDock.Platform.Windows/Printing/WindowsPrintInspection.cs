using PrintDock.Core;
using PrintDock.Core.Capabilities;
using PrintDock.Core.Contracts;
using PrintDock.Core.Targets;

namespace PrintDock.Platform.Windows.Printing;

/// <summary>Raw values from Win32 spooler/service APIs; errors keep native codes.</summary>
public sealed record RawWindowsPrintState(
    PrintServiceState ServiceState,
    int? ServiceNativeError,
    IReadOnlyList<LocalPrinterInfo>? Printers,
    int? InventoryNativeError);

public interface IWindowsPrintSource
{
    RawWindowsPrintState Read();
}

/// <summary>
/// Pure mapper from raw Win32 state to structured probe results:
/// PRINT.LOCAL_SPOOLER, PRINT.LOCAL_INVENTORY, PRINT.CONNECTION,
/// PRINT.DRIVER, PRINT.QUEUE. A stopped spooler degrades inventory to
/// Unknown instead of crashing the session.
/// </summary>
public static class WindowsPrintMapper
{
    // PRINTER_STATUS_* flags (winspool.h).
    private const uint StatusPaused = 0x00000001;
    private const uint StatusError = 0x00000002;
    private const uint StatusPaperJam = 0x00000008;
    private const uint StatusPaperOut = 0x00000010;
    private const uint StatusOffline = 0x00000080;

    public static (IReadOnlyList<DiagnosticResult> Results, LocalPrintSnapshot Snapshot) Map(
        RawWindowsPrintState raw,
        SmbPrinterTarget? target,
        Guid correlationId,
        DateTimeOffset observedAtUtc,
        TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(raw);
        List<DiagnosticResult> results = new();
        IReadOnlyList<LocalPrinterInfo> printers = raw.Printers ?? Array.Empty<LocalPrinterInfo>();

        DiagnosticResult Make(
            string id, DiagnosticStatus status, string summary,
            IReadOnlyList<Evidence> evidence, SystemError? error = null) =>
            new(new DiagnosticId(id), status, summary, evidence, error,
                observedAtUtc, duration, correlationId);

        Evidence Ev(string key, string summary, string value) => new(key, summary, value, observedAtUtc);

        // PRINT.LOCAL_SPOOLER
        results.Add(raw.ServiceState switch
        {
            PrintServiceState.Running => Make(
                "PRINT.LOCAL_SPOOLER", DiagnosticStatus.Pass, "Print Spooler is running.",
                new[] { Ev("service.spooler", "Spooler state", "Running") }),
            PrintServiceState.Stopped => Make(
                "PRINT.LOCAL_SPOOLER", DiagnosticStatus.Fail, "Print Spooler is stopped.",
                new[] { Ev("service.spooler", "Spooler state", "Stopped") },
                new SystemError("windows.spooler", "query-status",
                    raw.ServiceNativeError ?? 1062, "ERROR_SERVICE_NOT_ACTIVE",
                    "Print Spooler service is not running.")),
            PrintServiceState.NotFound => Make(
                "PRINT.LOCAL_SPOOLER", DiagnosticStatus.Fail, "Print Spooler service was not found.",
                new[] { Ev("service.spooler", "Spooler state", "NotFound") },
                new SystemError("windows.spooler", "open-service",
                    raw.ServiceNativeError ?? 1060, "ERROR_SERVICE_DOES_NOT_EXIST",
                    "Print Spooler service does not exist.")),
            _ => Make(
                "PRINT.LOCAL_SPOOLER", DiagnosticStatus.Warning,
                "Print Spooler state could not be determined.",
                new[] { Ev("service.spooler", "Spooler state", raw.ServiceState.ToString()) }),
        });

        // PRINT.LOCAL_INVENTORY
        if (raw.Printers is null)
        {
            results.Add(Make(
                "PRINT.LOCAL_INVENTORY", DiagnosticStatus.Unknown,
                "Printer inventory could not be read.",
                new[] { Ev("inventory", "Enumeration result", "unavailable") },
                raw.InventoryNativeError is null
                    ? null
                    : new SystemError("windows.spooler", "enum-printers",
                        raw.InventoryNativeError, null, "Printer enumeration failed.")));
        }
        else
        {
            results.Add(Make(
                "PRINT.LOCAL_INVENTORY", DiagnosticStatus.Pass,
                $"{printers.Count} installed printer(s)/connection(s) found.",
                new[]
                {
                    Ev("inventory.count", "Printer count", printers.Count.ToString()),
                    Ev("inventory.names", "Printer names",
                        string.Join(", ", printers.Take(20).Select(p => p.Name))),
                }));
        }

        // PRINT.CONNECTION
        if (target is null)
        {
            results.Add(Make(
                "PRINT.CONNECTION", DiagnosticStatus.Skipped,
                "No target connection was requested.", Array.Empty<Evidence>()));
        }
        else if (raw.Printers is null)
        {
            results.Add(Make(
                "PRINT.CONNECTION", DiagnosticStatus.Unknown,
                "Target connection could not be checked because inventory is unavailable.",
                new[] { Ev("connection.target", "Connection target", target.ToUncPath()) }));
        }
        else
        {
            string unc = target.ToUncPath();
            LocalPrinterInfo? match = printers.FirstOrDefault(p =>
                string.Equals(p.Name, unc, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                results.Add(Make(
                    "PRINT.CONNECTION", DiagnosticStatus.Warning,
                    "Target printer connection is not installed on this machine.",
                    new[] { Ev("connection.target", "Connection target", unc) }));
            }
            else if ((match.StatusFlags & (StatusError | StatusOffline)) != 0)
            {
                results.Add(Make(
                    "PRINT.CONNECTION", DiagnosticStatus.Warning,
                    "Target connection exists but reports an error/offline state; it may be stale.",
                    new[]
                    {
                        Ev("connection.target", "Connection target", unc),
                        Ev("connection.status_flags", "Printer status flags",
                            $"0x{match.StatusFlags:X8}"),
                    }));
            }
            else
            {
                results.Add(Make(
                    "PRINT.CONNECTION", DiagnosticStatus.Pass,
                    "Target printer connection exists.",
                    new[] { Ev("connection.target", "Connection target", unc) }));
            }
        }

        // PRINT.DRIVER
        if (raw.Printers is null)
        {
            results.Add(Make(
                "PRINT.DRIVER", DiagnosticStatus.Unknown,
                "Driver metadata could not be read.", Array.Empty<Evidence>()));
        }
        else
        {
            string[] drivers = printers
                .Select(p => p.DriverName)
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Cast<string>()
                .ToArray();
            int missingDriver = printers.Count(p => string.IsNullOrWhiteSpace(p.DriverName));
            results.Add(missingDriver == 0
                ? Make(
                    "PRINT.DRIVER", DiagnosticStatus.Pass,
                    "Driver metadata is present for installed printers.",
                    new[] { Ev("driver.names", "Driver names", string.Join(", ", drivers.Take(20))) })
                : Make(
                    "PRINT.DRIVER", DiagnosticStatus.Warning,
                    $"{missingDriver} printer(s) have no driver metadata.",
                    new[] { Ev("driver.names", "Driver names", string.Join(", ", drivers.Take(20))) }));
        }

        // PRINT.QUEUE
        if (raw.Printers is null)
        {
            results.Add(Make(
                "PRINT.QUEUE", DiagnosticStatus.Unknown,
                "Queue state could not be read.", Array.Empty<Evidence>()));
        }
        else
        {
            int jobs = printers.Sum(p => p.JobCount);
            int errorJobs = printers.Sum(p => p.ErrorJobCount);
            LocalPrinterInfo[] problemQueues = printers
                .Where(p => (p.StatusFlags &
                    (StatusPaused | StatusError | StatusPaperJam | StatusPaperOut | StatusOffline)) != 0)
                .ToArray();
            if (problemQueues.Length > 0 || errorJobs > 0)
            {
                results.Add(Make(
                    "PRINT.QUEUE", DiagnosticStatus.Warning,
                    "One or more queues report a paused/error state or error jobs.",
                    new[]
                    {
                        Ev("queue.jobs", "Queued jobs", jobs.ToString()),
                        Ev("queue.error_jobs", "Error jobs", errorJobs.ToString()),
                        Ev("queue.problem_printers", "Problem queues",
                            string.Join(", ", problemQueues.Select(p => p.Name))),
                    }));
            }
            else
            {
                results.Add(Make(
                    "PRINT.QUEUE", DiagnosticStatus.Pass,
                    "No queue error state observed.",
                    new[] { Ev("queue.jobs", "Queued jobs", jobs.ToString()) }));
            }
        }

        return (results, new LocalPrintSnapshot(raw.ServiceState, printers));
    }
}

/// <summary>Read-only Windows local print inspector with a hard timeout.</summary>
public sealed class WindowsLocalPrintInspector : ILocalPrintInspector
{
    private readonly IWindowsPrintSource _source;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _timeout;

    public WindowsLocalPrintInspector(
        IWindowsPrintSource source,
        TimeProvider? timeProvider = null,
        TimeSpan? timeout = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _timeout = timeout ?? TimeSpan.FromSeconds(10);
    }

    public PlatformKind Platform => PlatformKind.Windows;

    public async Task<(IReadOnlyList<DiagnosticResult> Results, LocalPrintSnapshot? Snapshot)> InspectAsync(
        Guid correlationId,
        SmbPrinterTarget? target = null,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset observedAt = _timeProvider.GetUtcNow();
        long start = _timeProvider.GetTimestamp();

        if (!OperatingSystem.IsWindows())
        {
            DiagnosticResult unsupported = new(
                new DiagnosticId("PRINT.LOCAL_SPOOLER"),
                DiagnosticStatus.Unsupported,
                "Windows print inspection is not applicable on this platform.",
                Array.Empty<Evidence>(), null, observedAt,
                _timeProvider.GetElapsedTime(start), correlationId);
            return (new[] { unsupported }, null);
        }

        RawWindowsPrintState raw;
        try
        {
            raw = await Task.Run(_source.Read, cancellationToken)
                .WaitAsync(_timeout, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            raw = new RawWindowsPrintState(PrintServiceState.Unknown, null, null, null);
        }

        (IReadOnlyList<DiagnosticResult> results, LocalPrintSnapshot snapshot) = WindowsPrintMapper.Map(
            raw, target, correlationId, observedAt, _timeProvider.GetElapsedTime(start));
        return (results, snapshot);
    }
}
