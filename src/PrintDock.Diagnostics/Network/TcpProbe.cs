using System.Net;
using System.Net.Sockets;
using PrintDock.Core.Contracts;

namespace PrintDock.Diagnostics.Network;

/// <summary>
/// NET.TCP_445: TCP connect probe for the SMB port. A failure is evidence for
/// a network/firewall/SMB-service problem; it does not by itself prove the
/// printer share is missing. The port is configurable for integration tests.
/// </summary>
public sealed class TcpProbe
{
    public const int SmbPort = 445;

    public static DiagnosticId Id { get; } = new("NET.TCP_445");

    private readonly ITcpConnector _connector;
    private readonly TimeProvider _timeProvider;

    public TcpProbe(ITcpConnector connector, TimeProvider? timeProvider = null)
    {
        _connector = connector ?? throw new ArgumentNullException(nameof(connector));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<DiagnosticResult> RunAsync(
        IPAddress address,
        Guid correlationId,
        int port = SmbPort,
        ProbeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(address);
        options ??= ProbeOptions.Default;
        DateTimeOffset started = _timeProvider.GetUtcNow();
        long startTimestamp = _timeProvider.GetTimestamp();
        string key = port == SmbPort ? "tcp.445" : $"tcp.{port}";

        DiagnosticResult Make(DiagnosticStatus status, string summary, string value, SystemError? error) => new(
            Id, status, summary,
            new[] { new Evidence(key, $"TCP {port} connect result", value, started) },
            error, started, _timeProvider.GetElapsedTime(startTimestamp), correlationId);

        try
        {
            await _connector
                .ConnectAsync(address, port, options.Timeout, cancellationToken)
                .ConfigureAwait(false);
            return Make(DiagnosticStatus.Pass, $"TCP {port} is reachable.", "open", null);
        }
        catch (TimeoutException)
        {
            return Make(
                DiagnosticStatus.Fail,
                $"TCP {port} did not answer in time.",
                "timeout",
                new SystemError("socket", "connect", null, "TIMEOUT", $"TCP {port} connect timed out."));
        }
        catch (SocketException exception)
        {
            return Make(
                DiagnosticStatus.Fail,
                $"TCP {port} connect failed.",
                exception.SocketErrorCode.ToString(),
                new SystemError(
                    "socket", "connect", exception.ErrorCode, exception.SocketErrorCode.ToString(),
                    $"TCP {port} connect failed."));
        }
    }
}
