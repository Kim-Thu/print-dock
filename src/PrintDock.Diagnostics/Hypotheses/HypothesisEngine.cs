using PrintDock.Core.Contracts;

namespace PrintDock.Diagnostics.Hypotheses;

/// <summary>
/// Evidence-based root-cause hypothesis engine. Rules read structured
/// <see cref="DiagnosticResult"/> values only (status, stable id, native error
/// code/symbolic name) — never localized message text. Every hypothesis
/// carries supporting/contradicting evidence, confidence, missing evidence
/// and a safe recommended action. Unknown is a valid outcome, and no rule
/// maps an error code directly to a mutation (for example 0x0000011B never
/// becomes "edit the registry").
/// </summary>
public sealed class HypothesisEngine
{
    public IReadOnlyList<Hypothesis> Analyze(
        IReadOnlyList<DiagnosticResult> results,
        string? inputError = null)
    {
        ArgumentNullException.ThrowIfNull(results);
        List<Hypothesis> hypotheses = new();

        if (!string.IsNullOrWhiteSpace(inputError))
        {
            hypotheses.Add(new Hypothesis(
                "HYP.INVALID_INPUT",
                "Invalid input",
                $"The target input was rejected before any probe ran: {inputError.Trim()}",
                0.95,
                Array.Empty<Evidence>(),
                Array.Empty<Evidence>(),
                Array.Empty<string>(),
                "Correct the server/share input and run diagnostics again."));
            return hypotheses;
        }

        DiagnosticResult? resolve = Find(results, "NET.RESOLVE_HOST");
        DiagnosticResult? reachability = Find(results, "NET.REACHABILITY");
        DiagnosticResult? tcp445 = Find(results, "NET.TCP_445");
        DiagnosticResult? service = Find(results, "PRINT.SERVICE_STATUS") ??
                                    Find(results, "PRINT.LOCAL_SPOOLER");
        DiagnosticResult? connection = Find(results, "PRINT.CONNECTION_EXISTS") ??
                                       Find(results, "PRINT.CONNECTION");
        DiagnosticResult? inventory = Find(results, "PRINT.INVENTORY") ??
                                      Find(results, "PRINT.LOCAL_INVENTORY");
        DiagnosticResult? queue = Find(results, "PRINT.QUEUE_STATE") ??
                                  Find(results, "LINUX.CUPS.QUEUE_STATE") ??
                                  Find(results, "PRINT.QUEUE");

        if (resolve?.Status == DiagnosticStatus.Fail)
        {
            hypotheses.Add(new Hypothesis(
                "HYP.NAME_RESOLUTION_FAILURE",
                "Name resolution failure",
                "The hostname did not resolve, so no network or printer probe can succeed yet.",
                0.85,
                resolve.Evidence,
                Array.Empty<Evidence>(),
                new[] { "Probe by IP address to separate DNS from server availability" },
                "Check the hostname spelling and DNS, or try the server IP address."));
        }

        if (tcp445?.Status == DiagnosticStatus.Fail)
        {
            bool icmpAlsoBad = reachability?.Status is DiagnosticStatus.Warning or DiagnosticStatus.Fail;
            bool icmpOk = reachability?.Status == DiagnosticStatus.Pass;
            if (icmpAlsoBad)
            {
                hypotheses.Add(new Hypothesis(
                    "HYP.NETWORK_PATH_UNAVAILABLE",
                    "Network path unavailable",
                    "Both ICMP and TCP/445 failed; the server may be offline or unreachable on this network path.",
                    0.7,
                    tcp445.Evidence.Concat(reachability!.Evidence).ToArray(),
                    Array.Empty<Evidence>(),
                    new[] { "Probe another known host on the same subnet" },
                    "Check that the server is powered on and on the same network."));
            }
            else
            {
                hypotheses.Add(new Hypothesis(
                    "HYP.SMB_UNAVAILABLE",
                    "SMB service unavailable or blocked",
                    icmpOk
                        ? "The host answers ICMP but TCP/445 does not; SMB may be stopped or firewalled."
                        : "TCP/445 did not answer; SMB may be stopped, firewalled, or the host may be offline.",
                    icmpOk ? 0.75 : 0.55,
                    tcp445.Evidence,
                    icmpOk ? reachability!.Evidence : Array.Empty<Evidence>(),
                    icmpOk
                        ? Array.Empty<string>()
                        : new[] { "ICMP reachability result" },
                    "Check the SMB service and firewall on the server; do not conclude the share is missing yet."));
            }
        }

        if (service?.Status == DiagnosticStatus.Fail)
        {
            hypotheses.Add(new Hypothesis(
                "HYP.LOCAL_SPOOLER_STOPPED",
                "Local print service stopped",
                "The local print service (Print Spooler/CUPS) is not running, so queues cannot be read or used.",
                0.9,
                service.Evidence,
                Array.Empty<Evidence>(),
                Array.Empty<string>(),
                "Review the repair plan to restart the local print service."));
        }
        else if (service?.Status == DiagnosticStatus.Unavailable)
        {
            hypotheses.Add(new Hypothesis(
                "HYP.LOCAL_SPOOLER_STOPPED",
                "Local print service unavailable",
                "The local print service is missing or unreachable on this machine.",
                0.8,
                service.Evidence,
                Array.Empty<Evidence>(),
                new[] { "Whether the print service is installed" },
                "Install or start the local print service, then run diagnostics again."));
        }

        if (connection is not null)
        {
            SystemError? error = connection.Error;
            if (connection.Status == DiagnosticStatus.Fail && IsAccessDenied(error))
            {
                hypotheses.Add(new Hypothesis(
                    "HYP.PERMISSION_DENIED",
                    "Printer connection permission denied",
                    "The server answered but denied access to the printer share.",
                    0.9,
                    connection.Evidence,
                    Array.Empty<Evidence>(),
                    Array.Empty<string>(),
                    "Check share permissions and the account used; PrintDock does not change permissions automatically."));
            }
            else if (connection.Status == DiagnosticStatus.Fail && IsShareNotFound(error))
            {
                hypotheses.Add(new Hypothesis(
                    "HYP.PRINTER_SHARE_NOT_FOUND",
                    "Printer share not found",
                    "The server answered but the named printer share does not exist there.",
                    0.85,
                    connection.Evidence,
                    Array.Empty<Evidence>(),
                    new[] { "List of shares published by the server" },
                    "Verify the share name on the server (share name, not display name)."));
            }
            else if (connection.Status == DiagnosticStatus.Warning)
            {
                hypotheses.Add(new Hypothesis(
                    "HYP.EXISTING_CONNECTION_CONFLICT",
                    "Existing connection conflict",
                    "An existing printer connection looks stale or points at a target that no longer answers.",
                    0.7,
                    connection.Evidence,
                    Array.Empty<Evidence>(),
                    Array.Empty<string>(),
                    "Review the exact stale connection before removing anything."));
            }
        }

        if (inventory?.Status is DiagnosticStatus.Warning or DiagnosticStatus.Fail &&
            inventory.Evidence.Any(e => e.Key.Contains("driver", StringComparison.OrdinalIgnoreCase)))
        {
            hypotheses.Add(new Hypothesis(
                "HYP.DRIVER_UNAVAILABLE_OR_INVALID",
                "Driver unavailable or invalid",
                "The printer exists but its driver reported a problem.",
                0.7,
                inventory.Evidence,
                Array.Empty<Evidence>(),
                new[] { "Driver name and version" },
                "Check the driver package for this printer model; PrintDock does not install drivers automatically."));
        }

        if (queue?.Status is DiagnosticStatus.Fail or DiagnosticStatus.Warning)
        {
            hypotheses.Add(new Hypothesis(
                "HYP.QUEUE_PROBLEM",
                "Print queue problem",
                "The print queue is disabled, rejecting jobs, or in an error state.",
                0.85,
                queue.Evidence,
                Array.Empty<Evidence>(),
                Array.Empty<string>(),
                "Review the queue state and stuck jobs before clearing anything."));
        }

        DiagnosticResult? policy = results.FirstOrDefault(result =>
            result.Error?.NativeCode == 0x0000011B ||
            (result.Error?.SymbolicName?.Contains("RPC", StringComparison.OrdinalIgnoreCase) ?? false));
        if (policy is not null)
        {
            hypotheses.Add(new Hypothesis(
                "HYP.POLICY_OR_RPC_RESTRICTION",
                "Policy or RPC restriction",
                "A native error associated with print RPC/policy restrictions was observed. " +
                "This is a signal to collect more evidence, not a recipe for a registry change.",
                0.6,
                policy.Evidence,
                Array.Empty<Evidence>(),
                new[] { "Client/server policy state", "RPC endpoint reachability" },
                "Collect policy and RPC evidence for a technician. No automatic registry change is recommended."));
        }

        // 0x00000709 (1801) on connect while enumeration succeeds is the
        // Windows 11 22H2+ RPC-over-TCP vs named-pipes mismatch pattern
        // (issue #16 research). It must not be read as "share missing" alone.
        DiagnosticResult? connection709 = results.FirstOrDefault(result =>
            result.Id.Value == "PRINT.CONNECTION_EXISTS" &&
            result.Error?.NativeCode == 1801);
        DiagnosticResult? enumeration = Find(results, "PRINT.REMOTE_SHARES");
        if (connection709 is not null && enumeration?.Status == DiagnosticStatus.Pass)
        {
            hypotheses.Add(new Hypothesis(
                "HYP.RPC_TRANSPORT_MISMATCH",
                "RPC transport mismatch (0x00000709 pattern)",
                "Share enumeration succeeded but connecting failed with 0x00000709. " +
                "On Windows 11 22H2+ this matches the RPC over TCP vs named pipes " +
                "transport change, or connecting through a DNS alias.",
                0.65,
                connection709.Evidence.Concat(enumeration.Evidence).ToArray(),
                Array.Empty<Evidence>(),
                new[] { "Client Windows build", "RPC transport policy (WIN.PRINT.RPC_POLICY)", "Whether the server name is a DNS alias" },
                "Verify the real host name and RPC transport policy evidence. No automatic registry change is recommended."));
        }

        bool anyFailure = results.Any(result =>
            result.Status is DiagnosticStatus.Fail or DiagnosticStatus.Warning);
        if (hypotheses.Count == 0 && anyFailure)
        {
            hypotheses.Add(new Hypothesis(
                "HYP.UNKNOWN",
                "Unknown cause",
                "Probes reported problems, but the evidence does not match a known root cause yet.",
                0.3,
                results.Where(r => r.Status == DiagnosticStatus.Fail)
                    .SelectMany(r => r.Evidence).ToArray(),
                Array.Empty<Evidence>(),
                new[] { "More probe evidence from the next diagnostic phase" },
                "Export the support report for a technician."));
        }

        return hypotheses
            .OrderByDescending(hypothesis => hypothesis.Confidence)
            .ToArray();
    }

    private static DiagnosticResult? Find(IReadOnlyList<DiagnosticResult> results, string id) =>
        results.FirstOrDefault(result => result.Id.Value == id);

    private static bool IsAccessDenied(SystemError? error) =>
        error?.NativeCode == 5 ||
        string.Equals(error?.SymbolicName, "ERROR_ACCESS_DENIED", StringComparison.OrdinalIgnoreCase) ||
        error?.NativeCode == 401;

    private static bool IsShareNotFound(SystemError? error) =>
        error?.NativeCode is 1801 or 67 ||
        string.Equals(error?.SymbolicName, "ERROR_INVALID_PRINTER_NAME", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(error?.SymbolicName, "ERROR_BAD_NET_NAME", StringComparison.OrdinalIgnoreCase);
}
