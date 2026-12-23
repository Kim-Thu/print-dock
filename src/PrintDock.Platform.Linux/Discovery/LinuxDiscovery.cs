using System.Runtime.InteropServices;
using PrintDock.Core;
using PrintDock.Core.Capabilities;
using PrintDock.Core.Contracts;
using PrintDock.Platform.Linux.Processes;

namespace PrintDock.Platform.Linux.Discovery;

/// <summary>Raw detected Linux values; null means unreadable.</summary>
public sealed record RawLinuxEnvironment(
    string? DistroId,
    string? DistroName,
    string? DistroVersion,
    string? Kernel,
    string Architecture,
    string? Hostname,
    bool? IsRoot,
    bool HasSystemd,
    bool CupsClientAvailable,
    bool CupsSocketAvailable,
    bool IppClientAvailable,
    bool SambaClientAvailable);

public interface ILinuxEnvironmentSource
{
    RawLinuxEnvironment Read();
}

/// <summary>
/// Pure mapper to LINUX.ENVIRONMENT / LINUX.CUPS_CAPABILITY /
/// LINUX.SAMBA_CAPABILITY / LINUX.SERVICE_MANAGER results. Missing CUPS or
/// Samba is Unavailable, missing systemd is a Warning with the detected
/// alternative left to later phases — never a crash.
/// </summary>
public static class LinuxDiscoveryMapper
{
    public static (IReadOnlyList<DiagnosticResult> Results, LinuxCapabilityReport Report) Map(
        RawLinuxEnvironment raw,
        Guid correlationId,
        DateTimeOffset observedAtUtc,
        TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(raw);
        List<string> warnings = new();
        if (raw.DistroId is null)
        {
            warnings.Add("Distro could not be identified from /etc/os-release.");
        }

        if (raw.IsRoot is null)
        {
            warnings.Add("Privilege context could not be determined.");
        }

        LinuxCapabilityReport report = new(
            raw.DistroId, raw.DistroName, raw.DistroVersion, raw.Kernel,
            raw.Architecture, raw.Hostname, raw.IsRoot, raw.HasSystemd,
            raw.CupsClientAvailable, raw.CupsSocketAvailable,
            raw.IppClientAvailable, raw.SambaClientAvailable, warnings);

        DiagnosticResult Make(
            string id, DiagnosticStatus status, string summary, params Evidence[] evidence) =>
            new(new DiagnosticId(id), status, summary, evidence, null,
                observedAtUtc, duration, correlationId);

        Evidence Ev(string key, string summary, string value) => new(key, summary, value, observedAtUtc);

        List<DiagnosticResult> results = new()
        {
            Make(
                "LINUX.ENVIRONMENT",
                warnings.Count == 0 ? DiagnosticStatus.Pass : DiagnosticStatus.Warning,
                "Linux environment detected.",
                Ev("env.distro", "Distro",
                    $"{raw.DistroName ?? raw.DistroId ?? "unknown"} {raw.DistroVersion ?? string.Empty}".Trim()),
                Ev("env.kernel", "Kernel", raw.Kernel ?? "unknown"),
                Ev("env.architecture", "Architecture", raw.Architecture),
                Ev("env.hostname", "Hostname", raw.Hostname ?? "unknown"),
                Ev("env.root", "Running as root", raw.IsRoot?.ToString() ?? "unknown")),
            Make(
                "LINUX.CUPS_CAPABILITY",
                raw.CupsClientAvailable || raw.CupsSocketAvailable
                    ? DiagnosticStatus.Pass
                    : DiagnosticStatus.Unavailable,
                raw.CupsClientAvailable || raw.CupsSocketAvailable
                    ? "CUPS capability detected."
                    : "CUPS client/service not detected on this system.",
                Ev("cups.client", "CUPS client tools", raw.CupsClientAvailable.ToString()),
                Ev("cups.socket", "CUPS socket", raw.CupsSocketAvailable.ToString()),
                Ev("ipp.client", "IPP client tools", raw.IppClientAvailable.ToString())),
            Make(
                "LINUX.SAMBA_CAPABILITY",
                raw.SambaClientAvailable ? DiagnosticStatus.Pass : DiagnosticStatus.Unavailable,
                raw.SambaClientAvailable
                    ? "Samba/SMB client capability detected."
                    : "Samba/SMB client not detected on this system.",
                Ev("samba.client", "smbclient available", raw.SambaClientAvailable.ToString())),
            Make(
                "LINUX.SERVICE_MANAGER",
                raw.HasSystemd ? DiagnosticStatus.Pass : DiagnosticStatus.Warning,
                raw.HasSystemd
                    ? "systemd service management detected."
                    : "systemd not detected; service management differs on this distro.",
                Ev("service.systemd", "systemd present", raw.HasSystemd.ToString())),
        };
        return (results, report);
    }
}

/// <summary>Read-only Linux discovery; works without root.</summary>
public sealed class LinuxCapabilityCollector : ILinuxCapabilityCollector
{
    private readonly ILinuxEnvironmentSource _source;
    private readonly TimeProvider _timeProvider;

    public LinuxCapabilityCollector(ILinuxEnvironmentSource source, TimeProvider? timeProvider = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public Task<(IReadOnlyList<DiagnosticResult> Results, LinuxCapabilityReport? Report)> CollectAsync(
        Guid correlationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DateTimeOffset observedAt = _timeProvider.GetUtcNow();
        long start = _timeProvider.GetTimestamp();

        if (!OperatingSystem.IsLinux())
        {
            DiagnosticResult unsupported = new(
                new DiagnosticId("LINUX.ENVIRONMENT"),
                DiagnosticStatus.Unsupported,
                "Linux discovery is not applicable on this platform.",
                Array.Empty<Evidence>(), null, observedAt,
                _timeProvider.GetElapsedTime(start), correlationId);
            return Task.FromResult<(IReadOnlyList<DiagnosticResult>, LinuxCapabilityReport?)>(
                (new[] { unsupported }, null));
        }

        RawLinuxEnvironment raw = _source.Read();
        (IReadOnlyList<DiagnosticResult> results, LinuxCapabilityReport report) =
            LinuxDiscoveryMapper.Map(raw, correlationId, observedAt, _timeProvider.GetElapsedTime(start));
        return Task.FromResult<(IReadOnlyList<DiagnosticResult>, LinuxCapabilityReport?)>((results, report));
    }
}

/// <summary>
/// Real source: /etc/os-release, kernel release file, PATH lookups and
/// well-known socket/runtime paths. No shell, no root requirement.
/// </summary>
public sealed class LinuxEnvironmentSource : ILinuxEnvironmentSource
{
    public RawLinuxEnvironment Read()
    {
        IReadOnlyDictionary<string, string> osRelease = ReadOsRelease();
        return new RawLinuxEnvironment(
            Get(osRelease, "ID"),
            Get(osRelease, "NAME"),
            Get(osRelease, "VERSION_ID"),
            ReadFirstLine("/proc/sys/kernel/osrelease"),
            RuntimeInformation.OSArchitecture.ToString(),
            SafeMachineName(),
            TryIsRoot(),
            Directory.Exists("/run/systemd/system"),
            SafeProcessRunner.FindOnPath("lpstat") is not null,
            File.Exists("/run/cups/cups.sock") || File.Exists("/var/run/cups/cups.sock"),
            SafeProcessRunner.FindOnPath("ipptool") is not null ||
                SafeProcessRunner.FindOnPath("lpinfo") is not null,
            SafeProcessRunner.FindOnPath("smbclient") is not null);
    }

    internal static IReadOnlyDictionary<string, string> ParseOsRelease(string content)
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        foreach (string line in content.Split('\n'))
        {
            int separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0)
            {
                continue;
            }

            string key = line[..separator].Trim();
            string value = line[(separator + 1)..].Trim().Trim('"');
            values[key] = value;
        }

        return values;
    }

    private static IReadOnlyDictionary<string, string> ReadOsRelease()
    {
        try
        {
            return File.Exists("/etc/os-release")
                ? ParseOsRelease(File.ReadAllText("/etc/os-release"))
                : new Dictionary<string, string>();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new Dictionary<string, string>();
        }
    }

    private static string? Get(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : null;

    private static string? ReadFirstLine(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadLines(path).FirstOrDefault()?.Trim() : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? SafeMachineName()
    {
        try
        {
            return Environment.MachineName;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static bool? TryIsRoot()
    {
        try
        {
            return NativeMethods.GetEffectiveUserId() == 0;
        }
        catch (Exception exception) when (
            exception is EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
    }

    private static class NativeMethods
    {
        [DllImport("libc", EntryPoint = "geteuid", ExactSpelling = true)]
        public static extern uint GetEffectiveUserId();
    }
}
