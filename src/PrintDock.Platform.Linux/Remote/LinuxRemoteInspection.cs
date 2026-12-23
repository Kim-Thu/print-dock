using System.Net;
using System.Security.Authentication;
using System.Text;
using System.Text.RegularExpressions;
using PrintDock.Core.Capabilities;
using PrintDock.Core.Contracts;
using PrintDock.Core.Targets;
using PrintDock.Platform.Linux.Processes;

namespace PrintDock.Platform.Linux.Remote;

/// <summary>Raw IPP outcome; HTTP/IPP status stay numeric.</summary>
public sealed record RawIppState(
    bool EndpointReachable,
    int? HttpStatus,
    int? IppStatus,
    string? FailureKind);

/// <summary>Raw SMB outcome from smbclient; NT_STATUS tokens stay symbolic.</summary>
public sealed record RawSmbState(
    bool ClientAvailable,
    IReadOnlyList<string>? Shares,
    string? EnumerationStatus,
    string? ShareAccessStatus);

public interface IIppTransport
{
    Task<RawIppState> GetPrinterAttributesAsync(
        IppPrinterTarget target, TimeSpan timeout, CancellationToken cancellationToken);
}

public interface ISmbTransport
{
    Task<RawSmbState> InspectAsync(
        SmbPrinterTarget target, TimeSpan timeout, CancellationToken cancellationToken);
}

/// <summary>
/// Pure mappers. IPP: NET.IPP_ENDPOINT + PRINT.CONNECTION_EXISTS (auth
/// failure distinct from network failure). SMB: PRINT.REMOTE_SHARES +
/// PRINT.CONNECTION_EXISTS with NT_STATUS mapping.
/// </summary>
public static class LinuxRemoteMapper
{
    public static IReadOnlyList<DiagnosticResult> MapIpp(
        RawIppState raw, IppPrinterTarget target, Guid correlationId,
        DateTimeOffset observedAtUtc, TimeSpan duration)
    {
        DiagnosticResult Make(
            string id, DiagnosticStatus status, string summary,
            IReadOnlyList<Evidence> evidence, SystemError? error = null) =>
            new(new DiagnosticId(id), status, summary, evidence, error,
                observedAtUtc, duration, correlationId);

        Evidence Ev(string key, string summary, string value) => new(key, summary, value, observedAtUtc);
        List<DiagnosticResult> results = new();

        if (!raw.EndpointReachable)
        {
            SystemError error = raw.FailureKind switch
            {
                "tls" => new SystemError("ipp", "tls-handshake", null, "TLS_FAILURE",
                    "TLS handshake with the IPP endpoint failed."),
                "timeout" => new SystemError("ipp", "connect", null, "TIMEOUT",
                    "IPP endpoint did not answer in time."),
                _ => new SystemError("ipp", "connect", null, "NETWORK_FAILURE",
                    "IPP endpoint could not be reached."),
            };
            results.Add(Make(
                "NET.IPP_ENDPOINT", DiagnosticStatus.Fail,
                "IPP endpoint is not reachable.",
                new[] { Ev("ipp.uri", "IPP URI", target.ToIppUri()) }, error));
            results.Add(Make(
                "PRINT.CONNECTION_EXISTS", DiagnosticStatus.Skipped,
                "Printer attributes were not queried because the endpoint is unreachable.",
                Array.Empty<Evidence>()));
            return results;
        }

        results.Add(Make(
            "NET.IPP_ENDPOINT", DiagnosticStatus.Pass,
            "IPP endpoint answered.",
            new[]
            {
                Ev("ipp.uri", "IPP URI", target.ToIppUri()),
                Ev("ipp.http_status", "HTTP status", raw.HttpStatus?.ToString() ?? "unknown"),
            }));

        if (raw.HttpStatus == 401 || raw.HttpStatus == 403)
        {
            results.Add(Make(
                "PRINT.CONNECTION_EXISTS", DiagnosticStatus.Fail,
                "IPP authentication failed; this is not a network failure.",
                new[] { Ev("ipp.auth", "IPP authentication", "rejected") },
                new SystemError("ipp", "get-printer-attributes", raw.HttpStatus,
                    "HTTP_UNAUTHORIZED", "IPP authentication is required or was rejected.")));
        }
        else if (raw.IppStatus is 0 or 1 or 2)
        {
            results.Add(Make(
                "PRINT.CONNECTION_EXISTS", DiagnosticStatus.Pass,
                "Printer attributes were returned by the IPP endpoint.",
                new[] { Ev("ipp.status", "IPP status code", $"0x{raw.IppStatus:X4}") }));
        }
        else
        {
            results.Add(Make(
                "PRINT.CONNECTION_EXISTS", DiagnosticStatus.Warning,
                "IPP endpoint answered but did not return printer attributes cleanly.",
                new[]
                {
                    Ev("ipp.http_status", "HTTP status", raw.HttpStatus?.ToString() ?? "unknown"),
                    Ev("ipp.status", "IPP status code",
                        raw.IppStatus is null ? "unknown" : $"0x{raw.IppStatus:X4}"),
                }));
        }

        return results;
    }

    public static IReadOnlyList<DiagnosticResult> MapSmb(
        RawSmbState raw, SmbPrinterTarget target, Guid correlationId,
        DateTimeOffset observedAtUtc, TimeSpan duration)
    {
        DiagnosticResult Make(
            string id, DiagnosticStatus status, string summary,
            IReadOnlyList<Evidence> evidence, SystemError? error = null) =>
            new(new DiagnosticId(id), status, summary, evidence, error,
                observedAtUtc, duration, correlationId);

        Evidence Ev(string key, string summary, string value) => new(key, summary, value, observedAtUtc);
        List<DiagnosticResult> results = new();

        if (!raw.ClientAvailable)
        {
            results.Add(Make(
                "PRINT.REMOTE_SHARES", DiagnosticStatus.Unavailable,
                "SMB client (smbclient) is not available on this system.",
                Array.Empty<Evidence>()));
            results.Add(Make(
                "PRINT.CONNECTION_EXISTS", DiagnosticStatus.Skipped,
                "Share access was not probed without an SMB client.",
                Array.Empty<Evidence>()));
            return results;
        }

        bool exactFound = raw.Shares?.Any(share =>
            string.Equals(share, target.Share.Value, StringComparison.OrdinalIgnoreCase)) ?? false;
        if (raw.Shares is null)
        {
            results.Add(Make(
                "PRINT.REMOTE_SHARES", DiagnosticStatus.Fail,
                "Remote shares could not be enumerated.",
                new[] { Ev("remote.server", "Remote server", target.Server.Host) },
                MapNtStatus("enumerate-shares", raw.EnumerationStatus)));
        }
        else
        {
            results.Add(Make(
                "PRINT.REMOTE_SHARES",
                exactFound ? DiagnosticStatus.Pass : DiagnosticStatus.Warning,
                exactFound
                    ? "Target share was found in the remote enumeration."
                    : "Enumeration succeeded but the target share was not listed.",
                new[]
                {
                    Ev("remote.shares", "Enumerated shares", string.Join(", ", raw.Shares.Take(20))),
                    Ev("remote.exact_share_found", "Exact share found", exactFound.ToString()),
                }));
        }

        if (raw.ShareAccessStatus is null)
        {
            results.Add(Make(
                "PRINT.CONNECTION_EXISTS", DiagnosticStatus.Pass,
                "Target share is accessible anonymously; no credential was stored.",
                new[] { Ev("connection.target", "Connection target", target.ToUncPath()) }));
        }
        else
        {
            results.Add(Make(
                "PRINT.CONNECTION_EXISTS", DiagnosticStatus.Fail,
                "Target share could not be opened.",
                new[] { Ev("connection.target", "Connection target", target.ToUncPath()) },
                MapNtStatus("open-share", raw.ShareAccessStatus)));
        }

        return results;
    }

    public static SystemError MapNtStatus(string operation, string? ntStatus)
    {
        (int? code, string? symbolic) = ntStatus switch
        {
            "NT_STATUS_ACCESS_DENIED" => ((int?)5, "ERROR_ACCESS_DENIED"),
            "NT_STATUS_BAD_NETWORK_NAME" => ((int?)67, "ERROR_BAD_NET_NAME"),
            "NT_STATUS_BAD_NETWORK_PATH" => ((int?)53, "ERROR_BAD_NETPATH"),
            "NT_STATUS_LOGON_FAILURE" => ((int?)1326, "ERROR_LOGON_FAILURE"),
            "NT_STATUS_CONNECTION_REFUSED" => ((int?)1225, "ERROR_CONNECTION_REFUSED"),
            "NT_STATUS_HOST_UNREACHABLE" => ((int?)1232, "ERROR_HOST_UNREACHABLE"),
            _ => (null, ntStatus),
        };
        return new SystemError("smb", operation, code, symbolic, "SMB operation failed.");
    }
}

/// <summary>Linux IPP/SMB inspector with timeouts and cancellation.</summary>
public sealed class LinuxRemoteInspector : ILinuxRemoteInspector
{
    private readonly IIppTransport _ipp;
    private readonly ISmbTransport _smb;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _timeout;

    public LinuxRemoteInspector(
        IIppTransport ipp, ISmbTransport smb,
        TimeProvider? timeProvider = null, TimeSpan? timeout = null)
    {
        _ipp = ipp ?? throw new ArgumentNullException(nameof(ipp));
        _smb = smb ?? throw new ArgumentNullException(nameof(smb));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _timeout = timeout ?? TimeSpan.FromSeconds(10);
    }

    public async Task<IReadOnlyList<DiagnosticResult>> InspectIppAsync(
        IppPrinterTarget target, Guid correlationId,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset observedAt = _timeProvider.GetUtcNow();
        long start = _timeProvider.GetTimestamp();
        if (!OperatingSystem.IsLinux())
        {
            return Unsupported("NET.IPP_ENDPOINT", correlationId, observedAt, start);
        }

        RawIppState raw = await _ipp
            .GetPrinterAttributesAsync(target, _timeout, cancellationToken)
            .ConfigureAwait(false);
        return LinuxRemoteMapper.MapIpp(
            raw, target, correlationId, observedAt, _timeProvider.GetElapsedTime(start));
    }

    public async Task<IReadOnlyList<DiagnosticResult>> InspectSmbAsync(
        SmbPrinterTarget target, Guid correlationId,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset observedAt = _timeProvider.GetUtcNow();
        long start = _timeProvider.GetTimestamp();
        if (!OperatingSystem.IsLinux())
        {
            return Unsupported("PRINT.REMOTE_SHARES", correlationId, observedAt, start);
        }

        RawSmbState raw = await _smb
            .InspectAsync(target, _timeout, cancellationToken)
            .ConfigureAwait(false);
        return LinuxRemoteMapper.MapSmb(
            raw, target, correlationId, observedAt, _timeProvider.GetElapsedTime(start));
    }

    private IReadOnlyList<DiagnosticResult> Unsupported(
        string id, Guid correlationId, DateTimeOffset observedAt, long start) =>
        new[]
        {
            new DiagnosticResult(
                new DiagnosticId(id), DiagnosticStatus.Unsupported,
                "Linux remote inspection is not applicable on this platform.",
                Array.Empty<Evidence>(), null, observedAt,
                _timeProvider.GetElapsedTime(start), correlationId),
        };
}

/// <summary>
/// Minimal IPP Get-Printer-Attributes client over HTTP(S). Sends one
/// read-only IPP request; parses only the status code. No credentials.
/// </summary>
public sealed class HttpIppTransport : IIppTransport
{
    private readonly HttpMessageHandler? _handler;

    public HttpIppTransport(HttpMessageHandler? handler = null) => _handler = handler;

    public async Task<RawIppState> GetPrinterAttributesAsync(
        IppPrinterTarget target, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using HttpClient client = _handler is null
            ? new HttpClient()
            : new HttpClient(_handler, disposeHandler: false);
        client.Timeout = Timeout.InfiniteTimeSpan;

        using CancellationTokenSource timeoutSource = new(timeout);
        using CancellationTokenSource linked =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);

        using HttpRequestMessage request = new(HttpMethod.Post, target.ToHttpUri())
        {
            Content = new ByteArrayContent(BuildGetPrinterAttributesRequest(target)),
        };
        request.Content.Headers.ContentType =
            new System.Net.Http.Headers.MediaTypeHeaderValue("application/ipp");

        try
        {
            using HttpResponseMessage response = await client
                .SendAsync(request, linked.Token)
                .ConfigureAwait(false);
            byte[] body = await response.Content
                .ReadAsByteArrayAsync(linked.Token)
                .ConfigureAwait(false);
            int? ippStatus = body.Length >= 4 ? (body[2] << 8) | body[3] : null;
            return new RawIppState(true, (int)response.StatusCode, ippStatus, null);
        }
        catch (OperationCanceledException) when (
            timeoutSource.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return new RawIppState(false, null, null, "timeout");
        }
        catch (HttpRequestException exception)
        {
            string kind = exception.InnerException is AuthenticationException
                ? "tls"
                : "network";
            return new RawIppState(false, null, null, kind);
        }
    }

    internal static byte[] BuildGetPrinterAttributesRequest(IppPrinterTarget target)
    {
        using MemoryStream stream = new();
        stream.WriteByte(0x02); // IPP version 2.0
        stream.WriteByte(0x00);
        stream.WriteByte(0x00); // operation: Get-Printer-Attributes (0x000B)
        stream.WriteByte(0x0B);
        stream.Write(new byte[] { 0x00, 0x00, 0x00, 0x01 }); // request-id
        stream.WriteByte(0x01); // operation-attributes-tag
        WriteAttribute(stream, 0x47, "attributes-charset", "utf-8");
        WriteAttribute(stream, 0x48, "attributes-natural-language", "en");
        WriteAttribute(stream, 0x45, "printer-uri", target.ToIppUri());
        stream.WriteByte(0x03); // end-of-attributes-tag
        return stream.ToArray();
    }

    private static void WriteAttribute(Stream stream, byte tag, string name, string value)
    {
        byte[] nameBytes = Encoding.ASCII.GetBytes(name);
        byte[] valueBytes = Encoding.UTF8.GetBytes(value);
        stream.WriteByte(tag);
        stream.WriteByte((byte)(nameBytes.Length >> 8));
        stream.WriteByte((byte)nameBytes.Length);
        stream.Write(nameBytes);
        stream.WriteByte((byte)(valueBytes.Length >> 8));
        stream.WriteByte((byte)valueBytes.Length);
        stream.Write(valueBytes);
    }
}

/// <summary>
/// smbclient source through the safe process adapter: anonymous (-N), fixed
/// arguments, target components as separate arguments, no credential stored.
/// </summary>
public sealed partial class SmbClientTransport : ISmbTransport
{
    private readonly IProcessRunner _runner;

    public SmbClientTransport(IProcessRunner runner) =>
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));

    public async Task<RawSmbState> InspectAsync(
        SmbPrinterTarget target, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ProcessRunResult list = await _runner.RunAsync(
            "smbclient",
            new[] { "-L", target.Server.Host, "-N", "-g" },
            timeout, cancellationToken).ConfigureAwait(false);
        if (list.ExitCode == -1 && !list.TimedOut)
        {
            return new RawSmbState(false, null, null, null);
        }

        (IReadOnlyList<string>? shares, string? enumerationStatus) = ParseShareList(list);

        ProcessRunResult access = await _runner.RunAsync(
            "smbclient",
            new[] { target.ToUncPath().Replace('\\', '/'), "-N", "-c", "exit" },
            timeout, cancellationToken).ConfigureAwait(false);
        string? accessStatus = access.ExitCode == 0
            ? null
            : ExtractNtStatus(access.StandardError) ?? ExtractNtStatus(access.StandardOutput) ??
              "NT_STATUS_UNSUCCESSFUL";

        return new RawSmbState(true, shares, enumerationStatus, accessStatus);
    }

    /// <summary>Parses smbclient -g output: Disk|name|comment / Printer|name|comment.</summary>
    public static (IReadOnlyList<string>? Shares, string? Status) ParseShareList(ProcessRunResult result)
    {
        string? status = ExtractNtStatus(result.StandardError) ?? ExtractNtStatus(result.StandardOutput);
        List<string> shares = new();
        foreach (string line in result.StandardOutput.Split(
                     '\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = line.Split('|');
            if (parts.Length >= 2 && (parts[0] == "Printer" || parts[0] == "Disk"))
            {
                shares.Add(parts[1]);
            }
        }

        return shares.Count > 0 || status is null
            ? (shares, status)
            : (null, status);
    }

    public static string? ExtractNtStatus(string output)
    {
        Match match = NtStatusPattern().Match(output);
        return match.Success ? match.Value : null;
    }

    [GeneratedRegex(@"NT_STATUS_[A-Z_]+")]
    private static partial Regex NtStatusPattern();
}
