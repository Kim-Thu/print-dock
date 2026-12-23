using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using PrintDock.Core.Contracts;
using PrintDock.Repairs;

namespace PrintDock.Platform.Windows.Elevation;

/// <summary>
/// Windows least-privilege elevation: the app runs asInvoker; only an action
/// that needs admin relaunches the same executable elevated with a single
/// repair id argument. Cancelling UAC (ERROR_CANCELLED 1223) is Declined,
/// not a crash. The elevated instance performs only that action.
/// </summary>
public sealed class WindowsElevationService : IElevationService
{
    public bool IsElevated => TryGetTokenElevation() ?? false;

    public Task<ElevationOutcome> RequestElevationAsync(
        RepairPlan plan,
        IReadOnlyList<string> extraArguments,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (IsElevated)
        {
            return Task.FromResult(ElevationOutcome.AlreadyElevated);
        }

        string? executable = System.Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable))
        {
            return Task.FromResult(ElevationOutcome.Failed);
        }

        ProcessStartInfo startInfo = new()
        {
            FileName = executable,
            UseShellExecute = true,
            Verb = "runas",
        };
        startInfo.ArgumentList.Add("--elevated-repair");
        startInfo.ArgumentList.Add(plan.Id.Value);
        foreach (string argument in extraArguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            using Process? process = Process.Start(startInfo);
            if (process is null)
            {
                return Task.FromResult(ElevationOutcome.Failed);
            }

            return WaitForExitAsync(process, cancellationToken);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            return Task.FromResult(ElevationOutcome.Declined);
        }
        catch (Win32Exception)
        {
            return Task.FromResult(ElevationOutcome.Failed);
        }
    }

    private static async Task<ElevationOutcome> WaitForExitAsync(
        Process process, CancellationToken cancellationToken)
    {
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return process.ExitCode == 0 ? ElevationOutcome.Granted : ElevationOutcome.Failed;
    }

    private static bool? TryGetTokenElevation()
    {
        if (!OperatingSystem.IsWindows() ||
            !NativeMethods.OpenProcessToken(
                NativeMethods.GetCurrentProcess(), 0x0008, out IntPtr token))
        {
            return null;
        }

        try
        {
            uint elevation = 0;
            return NativeMethods.GetTokenInformation(token, 20, ref elevation, sizeof(uint), out _)
                ? elevation != 0
                : null;
        }
        finally
        {
            NativeMethods.CloseHandle(token);
        }
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", ExactSpelling = true)]
        public static extern IntPtr GetCurrentProcess();

        [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool OpenProcessToken(
            IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

        [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetTokenInformation(
            IntPtr tokenHandle, int tokenInformationClass, ref uint tokenInformation,
            uint tokenInformationLength, out uint returnLength);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr handle);
    }
}
