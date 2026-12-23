using System.Runtime.InteropServices;
using PrintDock.Core;
using PrintDock.Core.Capabilities;
using PrintDock.Core.Contracts;

namespace PrintDock.Platform.Windows.Environment;

/// <summary>Raw values read from Windows typed APIs; null means unreadable.</summary>
public sealed record RawWindowsEnvironment(
    string? OsDescription,
    string? Edition,
    string? Version,
    string? Build,
    string Architecture,
    string ProcessArchitecture,
    string? Hostname,
    bool? IsElevated);

public interface IWindowsEnvironmentSource
{
    RawWindowsEnvironment Read();
}

/// <summary>
/// Maps raw Windows values to the Core snapshot + structured result. Pure and
/// unit-testable on any OS; unreadable fields become warnings, not crashes.
/// </summary>
public static class WindowsEnvironmentMapper
{
    public static DiagnosticId Id { get; } = new("ENV.WINDOWS_CONTEXT");

    public static (DiagnosticResult Result, PlatformEnvironment Environment) Map(
        RawWindowsEnvironment raw,
        string appVersion,
        Guid sessionId,
        DateTimeOffset collectedAtUtc,
        TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(raw);
        List<string> warnings = new();
        void WarnIfMissing(string? value, string field)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                warnings.Add($"{field} could not be read.");
            }
        }

        WarnIfMissing(raw.OsDescription, "OS description");
        WarnIfMissing(raw.Edition, "Windows edition");
        WarnIfMissing(raw.Version, "Windows version");
        WarnIfMissing(raw.Build, "Windows build");
        WarnIfMissing(raw.Hostname, "Hostname");
        if (raw.IsElevated is null)
        {
            warnings.Add("Elevation state could not be read.");
        }

        PlatformEnvironment environment = new(
            PlatformKind.Windows,
            NullIfBlank(raw.OsDescription),
            NullIfBlank(raw.Edition),
            NullIfBlank(raw.Version),
            NullIfBlank(raw.Build),
            raw.Architecture,
            raw.ProcessArchitecture,
            NullIfBlank(raw.Hostname),
            raw.IsElevated,
            appVersion,
            sessionId,
            collectedAtUtc,
            warnings);

        List<Evidence> evidence = new()
        {
            new("env.os", "Windows edition/version/build",
                $"{environment.OsEdition ?? "unknown"} {environment.OsVersion ?? "unknown"} " +
                $"(build {environment.OsBuild ?? "unknown"})", collectedAtUtc),
            new("env.architecture", "OS/process architecture",
                $"{environment.Architecture}/{environment.ProcessArchitecture}", collectedAtUtc),
            new("env.hostname", "Hostname", environment.Hostname ?? "unknown", collectedAtUtc),
            new("env.elevated", "Process elevated",
                environment.IsElevated?.ToString() ?? "unknown", collectedAtUtc),
            new("env.app_version", "App version", appVersion, collectedAtUtc),
        };

        DiagnosticResult result = new(
            Id,
            warnings.Count == 0 ? DiagnosticStatus.Pass : DiagnosticStatus.Warning,
            warnings.Count == 0
                ? "Windows environment collected."
                : "Windows environment collected with unreadable fields.",
            evidence,
            null,
            collectedAtUtc,
            duration,
            sessionId);
        return (result, environment);
    }

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// Read-only Windows environment collector. Runs non-admin, uses typed APIs
/// (runtime information, registry value reads, token elevation) and never
/// parses localized CLI output.
/// </summary>
public sealed class WindowsEnvironmentCollector : IEnvironmentCollector
{
    private readonly IWindowsEnvironmentSource _source;
    private readonly string _appVersion;
    private readonly TimeProvider _timeProvider;

    public WindowsEnvironmentCollector(
        IWindowsEnvironmentSource source,
        string appVersion,
        TimeProvider? timeProvider = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        ArgumentException.ThrowIfNullOrWhiteSpace(appVersion);
        _appVersion = appVersion;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public PlatformKind Platform => PlatformKind.Windows;

    public Task<(DiagnosticResult Result, PlatformEnvironment? Environment)> CollectAsync(
        Guid correlationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DateTimeOffset collectedAt = _timeProvider.GetUtcNow();
        long start = _timeProvider.GetTimestamp();

        if (!OperatingSystem.IsWindows())
        {
            DiagnosticResult unsupported = new(
                WindowsEnvironmentMapper.Id,
                DiagnosticStatus.Unsupported,
                "Windows environment collection is not applicable on this platform.",
                Array.Empty<Evidence>(),
                null,
                collectedAt,
                _timeProvider.GetElapsedTime(start),
                correlationId);
            return Task.FromResult<(DiagnosticResult, PlatformEnvironment?)>((unsupported, null));
        }

        RawWindowsEnvironment raw = _source.Read();
        (DiagnosticResult result, PlatformEnvironment environment) = WindowsEnvironmentMapper.Map(
            raw, _appVersion, correlationId, collectedAt, _timeProvider.GetElapsedTime(start));
        return Task.FromResult<(DiagnosticResult, PlatformEnvironment?)>((result, environment));
    }
}

/// <summary>Real Windows source. Every read is guarded; failures yield null.</summary>
public sealed class WindowsEnvironmentSource : IWindowsEnvironmentSource
{
    private const string CurrentVersionKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    public RawWindowsEnvironment Read()
    {
        Version osVersion = System.Environment.OSVersion.Version;
        return new RawWindowsEnvironment(
            RuntimeInformation.OSDescription,
            NativeMethods.ReadRegistryString(CurrentVersionKey, "EditionID") ??
                NativeMethods.ReadRegistryString(CurrentVersionKey, "ProductName"),
            osVersion.ToString(),
            NativeMethods.ReadRegistryString(CurrentVersionKey, "CurrentBuildNumber") ??
                osVersion.Build.ToString(System.Globalization.CultureInfo.InvariantCulture),
            RuntimeInformation.OSArchitecture.ToString(),
            RuntimeInformation.ProcessArchitecture.ToString(),
            SafeMachineName(),
            NativeMethods.TryGetTokenElevation());
    }

    private static string? SafeMachineName()
    {
        try
        {
            return System.Environment.MachineName;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static class NativeMethods
    {
        private const uint HkeyLocalMachine = 0x80000002;
        private const uint RrfRtRegSz = 0x00000002;
        private const uint TokenQuery = 0x0008;
        private const int TokenElevationClass = 20;

        public static string? ReadRegistryString(string subKey, string valueName)
        {
            try
            {
                return ReadRegistryStringCore(subKey, valueName);
            }
            catch (Exception exception) when (
                exception is EntryPointNotFoundException or DllNotFoundException)
            {
                return null;
            }
        }

        private static string? ReadRegistryStringCore(string subKey, string valueName)
        {
            uint size = 0;
            int status = RegGetValue(
                HkeyLocalMachine, subKey, valueName, RrfRtRegSz, IntPtr.Zero, null, ref size);
            if (status != 0 || size == 0)
            {
                return null;
            }

            char[] buffer = new char[size / sizeof(char)];
            status = RegGetValue(
                HkeyLocalMachine, subKey, valueName, RrfRtRegSz, IntPtr.Zero, buffer, ref size);
            if (status != 0)
            {
                return null;
            }

            string value = new string(buffer).TrimEnd('\0');
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        public static bool? TryGetTokenElevation()
        {
            if (!OpenProcessToken(GetCurrentProcess(), TokenQuery, out IntPtr token))
            {
                return null;
            }

            try
            {
                uint elevation = 0;
                return GetTokenInformation(
                        token, TokenElevationClass, ref elevation, sizeof(uint), out _)
                    ? elevation != 0
                    : null;
            }
            finally
            {
                CloseHandle(token);
            }
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegGetValueW", ExactSpelling = true)]
        private static extern int RegGetValue(
            uint hkey,
            string subKey,
            string valueName,
            uint flags,
            IntPtr type,
            char[]? data,
            ref uint dataSize);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool OpenProcessToken(
            IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

        [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetTokenInformation(
            IntPtr tokenHandle,
            int tokenInformationClass,
            ref uint tokenInformation,
            uint tokenInformationLength,
            out uint returnLength);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
