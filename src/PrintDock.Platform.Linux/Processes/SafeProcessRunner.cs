using System.Diagnostics;

namespace PrintDock.Platform.Linux.Processes;

public sealed record ProcessRunResult(int ExitCode, string StandardOutput, string StandardError, bool TimedOut);

/// <summary>
/// Safe process adapter for the few places a structured API does not exist
/// (for example lpstat). The executable is resolved from PATH by name and
/// arguments go through ArgumentList — never a shell, never string
/// concatenation of user input. Output is capped and time-boxed.
/// </summary>
public interface IProcessRunner
{
    Task<ProcessRunResult> RunAsync(
        string executableName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}

public sealed class SafeProcessRunner : IProcessRunner
{
    private const int MaxOutputChars = 64 * 1024;

    public async Task<ProcessRunResult> RunAsync(
        string executableName,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executableName);
        if (executableName.Contains('/') || executableName.Contains('\\') ||
            executableName.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException(
                "Executable must be a plain program name resolved from PATH.", nameof(executableName));
        }

        string? path = FindOnPath(executableName);
        if (path is null)
        {
            return new ProcessRunResult(-1, string.Empty, $"{executableName} not found on PATH.", false);
        }

        ProcessStartInfo startInfo = new()
        {
            FileName = path,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start {executableName}.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken)
                .WaitAsync(timeout, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Process already exited between timeout and kill.
            }

            return new ProcessRunResult(-1, Cap(await stdout), Cap(await stderr), true);
        }

        return new ProcessRunResult(process.ExitCode, Cap(await stdout), Cap(await stderr), false);
    }

    public static string? FindOnPath(string executableName)
    {
        string? pathVariable = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathVariable))
        {
            return null;
        }

        foreach (string directory in pathVariable.Split(':', StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(directory, executableName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string Cap(string value) =>
        value.Length <= MaxOutputChars ? value : value[..MaxOutputChars];
}
