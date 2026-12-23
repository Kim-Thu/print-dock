using System.Runtime.InteropServices;
using PrintDock.Core.Contracts;
using PrintDock.Platform.Linux.Processes;
using PrintDock.Repairs;

namespace PrintDock.Platform.Linux.Elevation;

/// <summary>
/// Linux least-privilege elevation via pkexec for the single repair action.
/// The whole app never runs as root. pkexec exit 126 (dialog dismissed /
/// not authorized) is Declined, not a crash.
/// </summary>
public sealed class LinuxElevationService : IElevationService
{
    private readonly IProcessRunner _runner;

    public LinuxElevationService(IProcessRunner runner) =>
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));

    public bool IsElevated => TryGetEffectiveUserId() == 0;

    public async Task<ElevationOutcome> RequestElevationAsync(
        RepairPlan plan,
        IReadOnlyList<string> extraArguments,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (IsElevated)
        {
            return ElevationOutcome.AlreadyElevated;
        }

        string? executable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable) ||
            SafeProcessRunner.FindOnPath("pkexec") is null)
        {
            return ElevationOutcome.Failed;
        }

        List<string> arguments = new() { executable, "--elevated-repair", plan.Id.Value };
        arguments.AddRange(extraArguments);
        ProcessRunResult result = await _runner.RunAsync(
            "pkexec",
            arguments,
            TimeSpan.FromMinutes(5),
            cancellationToken).ConfigureAwait(false);
        return result.ExitCode switch
        {
            0 => ElevationOutcome.Granted,
            126 => ElevationOutcome.Declined,
            _ => ElevationOutcome.Failed,
        };
    }

    private static uint? TryGetEffectiveUserId()
    {
        try
        {
            return NativeMethods.GetEffectiveUserId();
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
