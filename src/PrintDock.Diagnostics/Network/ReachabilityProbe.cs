using System.Net;
using System.Net.NetworkInformation;
using PrintDock.Core.Contracts;

namespace PrintDock.Diagnostics.Network;

/// <summary>
/// NET.REACHABILITY: ICMP echo as a supporting hint only. A failed ping is a
/// Warning, never proof the server is offline (ICMP is often filtered); when
/// ICMP itself is unavailable the result is Unavailable, not Fail.
/// </summary>
public sealed class ReachabilityProbe
{
    public static DiagnosticId Id { get; } = new("NET.REACHABILITY");

    private readonly IPingSender _pingSender;
    private readonly TimeProvider _timeProvider;

    public ReachabilityProbe(IPingSender pingSender, TimeProvider? timeProvider = null)
    {
        _pingSender = pingSender ?? throw new ArgumentNullException(nameof(pingSender));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<DiagnosticResult> RunAsync(
        IPAddress address,
        Guid correlationId,
        ProbeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(address);
        options ??= ProbeOptions.Default;
        DateTimeOffset started = _timeProvider.GetUtcNow();
        long startTimestamp = _timeProvider.GetTimestamp();

        DiagnosticResult Make(DiagnosticStatus status, string summary, string value) => new(
            Id, status, summary,
            new[] { new Evidence("icmp.echo", "ICMP echo result", value, started) },
            null, started, _timeProvider.GetElapsedTime(startTimestamp), correlationId);

        try
        {
            PingOutcome outcome = await _pingSender
                .SendAsync(address, options.Timeout, cancellationToken)
                .ConfigureAwait(false);
            return outcome switch
            {
                PingOutcome.Success => Make(DiagnosticStatus.Pass, "ICMP echo replied.", "reply"),
                PingOutcome.TimedOut => Make(
                    DiagnosticStatus.Warning,
                    "ICMP echo got no reply; this alone does not mean the server is offline.",
                    "timeout"),
                _ => Make(
                    DiagnosticStatus.Warning,
                    "ICMP reported the host unreachable; this alone does not mean the server is offline.",
                    "unreachable"),
            };
        }
        catch (PingException)
        {
            return Make(
                DiagnosticStatus.Unavailable,
                "ICMP is not available on this platform or process.",
                "unavailable");
        }
    }
}
