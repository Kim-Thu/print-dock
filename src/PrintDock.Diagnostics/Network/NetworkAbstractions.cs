using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PrintDock.Diagnostics.Network;

/// <summary>DNS resolution seam so probes are testable without a real network.</summary>
public interface IHostResolver
{
    Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken);
}

public sealed class DnsHostResolver : IHostResolver
{
    public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) =>
        Dns.GetHostAddressesAsync(host, cancellationToken);
}

/// <summary>TCP connect seam. Implementations throw <see cref="SocketException"/> on
/// connect failure and <see cref="TimeoutException"/> when the timeout elapses.</summary>
public interface ITcpConnector
{
    Task ConnectAsync(IPAddress address, int port, TimeSpan timeout, CancellationToken cancellationToken);
}

public sealed class TcpClientConnector : ITcpConnector
{
    public async Task ConnectAsync(
        IPAddress address, int port, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using TcpClient client = new(address.AddressFamily);
        using CancellationTokenSource timeoutSource = new(timeout);
        using CancellationTokenSource linked =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);
        try
        {
            await client.ConnectAsync(address, port, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeoutSource.IsCancellationRequested &&
                                                 !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"TCP connect to {address}:{port} timed out.");
        }
    }
}

public enum PingOutcome
{
    Success,
    TimedOut,
    Unreachable,
}

/// <summary>ICMP echo seam. Implementations throw <see cref="PingException"/> when
/// ICMP is not available on this platform/process at all.</summary>
public interface IPingSender
{
    Task<PingOutcome> SendAsync(IPAddress address, TimeSpan timeout, CancellationToken cancellationToken);
}

public sealed class SystemPingSender : IPingSender
{
    public async Task<PingOutcome> SendAsync(
        IPAddress address, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using Ping ping = new();
        PingReply reply = await ping
            .SendPingAsync(address, timeout, null, null, cancellationToken)
            .ConfigureAwait(false);
        return reply.Status switch
        {
            IPStatus.Success => PingOutcome.Success,
            IPStatus.TimedOut => PingOutcome.TimedOut,
            _ => PingOutcome.Unreachable,
        };
    }
}
