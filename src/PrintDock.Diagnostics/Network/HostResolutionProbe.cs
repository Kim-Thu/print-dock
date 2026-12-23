using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using PrintDock.Core.Contracts;
using PrintDock.Core.Targets;

namespace PrintDock.Diagnostics.Network;

/// <summary>
/// NET.RESOLVE_HOST: resolves a validated <see cref="ServerTarget"/>.
/// Invalid input cannot reach this probe (validation is #4); a resolution
/// failure here is a DNS/name problem, reported as structured evidence.
/// </summary>
public sealed class HostResolutionProbe
{
    public static DiagnosticId Id { get; } = new("NET.RESOLVE_HOST");

    private readonly IHostResolver _resolver;
    private readonly TimeProvider _timeProvider;

    public HostResolutionProbe(IHostResolver resolver, TimeProvider? timeProvider = null)
    {
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<(DiagnosticResult Result, IPAddress[] Addresses)> RunAsync(
        ServerTarget target,
        Guid correlationId,
        ProbeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        options ??= ProbeOptions.Default;
        DateTimeOffset started = _timeProvider.GetUtcNow();
        long startTimestamp = _timeProvider.GetTimestamp();

        if (target.Address is not null)
        {
            return (Result(
                DiagnosticStatus.Pass,
                "Target is an IP literal; no name resolution needed.",
                new[] { Evidence("dns.literal", "IP literal target", target.Host, started) },
                null, started, startTimestamp, correlationId),
                new[] { target.Address });
        }

        using CancellationTokenSource timeoutSource = new(options.Timeout);
        using CancellationTokenSource linked =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);
        try
        {
            IPAddress[] addresses = await _resolver
                .ResolveAsync(target.Host, linked.Token)
                .ConfigureAwait(false);
            if (addresses.Length == 0)
            {
                return (Result(
                    DiagnosticStatus.Fail,
                    "Hostname resolved to no addresses.",
                    new[] { Evidence("dns.query", "DNS query", target.Host, started) },
                    new SystemError("dns", "resolve", null, "NO_ADDRESSES", "Hostname resolved to no addresses."),
                    started, startTimestamp, correlationId),
                    addresses);
            }

            return (Result(
                DiagnosticStatus.Pass,
                "Hostname resolved.",
                new[]
                {
                    Evidence(
                        "dns.answer",
                        "Resolved addresses",
                        string.Join(", ", addresses.Select(address => address.ToString())),
                        started),
                },
                null, started, startTimestamp, correlationId),
                addresses);
        }
        catch (OperationCanceledException) when (timeoutSource.IsCancellationRequested &&
                                                 !cancellationToken.IsCancellationRequested)
        {
            return (Result(
                DiagnosticStatus.Fail,
                "Hostname resolution timed out.",
                new[] { Evidence("dns.query", "DNS query", target.Host, started) },
                new SystemError("dns", "resolve", null, "TIMEOUT", "Hostname resolution timed out."),
                started, startTimestamp, correlationId),
                Array.Empty<IPAddress>());
        }
        catch (SocketException exception)
        {
            return (Result(
                DiagnosticStatus.Fail,
                "Hostname could not be resolved.",
                new[] { Evidence("dns.query", "DNS query", target.Host, started) },
                new SystemError(
                    "dns", "resolve", exception.ErrorCode, exception.SocketErrorCode.ToString(),
                    "Hostname could not be resolved."),
                started, startTimestamp, correlationId),
                Array.Empty<IPAddress>());
        }
    }

    private Evidence Evidence(string key, string summary, string value, DateTimeOffset observed) =>
        new(key, summary, value, observed);

    private DiagnosticResult Result(
        DiagnosticStatus status,
        string summary,
        IReadOnlyList<Evidence> evidence,
        SystemError? error,
        DateTimeOffset started,
        long startTimestamp,
        Guid correlationId) =>
        new(Id, status, summary, evidence, error, started,
            _timeProvider.GetElapsedTime(startTimestamp), correlationId);
}
