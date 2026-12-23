using Avalonia;
using Microsoft.Extensions.DependencyInjection;
using PrintDock.Application;
using PrintDock.Diagnostics;
using PrintDock.Platform.Linux;
using PrintDock.Platform.Windows;
using PrintDock.Repairs;

namespace PrintDock.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length >= 1 && args[0] is "--version" or "--help")
        {
            Console.WriteLine(
                $"PrintDock {typeof(Program).Assembly.GetName().Version} - " +
                "diagnostic-first LAN printer recovery (Windows + Linux)");
            return;
        }

        ServiceCollection services = new();
        services.AddPrintDockDiagnostics();
        if (OperatingSystem.IsWindows())
        {
            services.AddWindowsPlatformAdapter();
        }
        else if (OperatingSystem.IsLinux())
        {
            services.AddLinuxPlatformAdapter();
        }

        services.AddPrintDockApplication();
        services.AddSingleton(provider => new RepairOrchestrator(
            provider.GetService<IElevationService>()));
        services.AddSingleton<Func<string, string,
            IReadOnlyList<PrintDock.Core.Contracts.DiagnosticResult>, IRepairAction?>>(
            provider => (serverInput, shareInput, results) =>
            {
                if (OperatingSystem.IsLinux())
                {
                    bool schedulerStopped = results.Any(r =>
                        r.Id.Value == "PRINT.SERVICE_STATUS" &&
                        r.Status == PrintDock.Core.Contracts.DiagnosticStatus.Fail);
                    if (schedulerStopped)
                    {
                        return provider.GetService<
                            PrintDock.Platform.Linux.Repairs.CupsRestartRepair>();
                    }

                    string? disabledQueue = results
                        .Where(r => r.Id.Value == "LINUX.CUPS.QUEUE_STATE" &&
                            r.Status == PrintDock.Core.Contracts.DiagnosticStatus.Fail)
                        .SelectMany(r => r.Evidence)
                        .FirstOrDefault(e => e.Key == "cups.disabled_queues")?.Value?
                        .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                        .FirstOrDefault();
                    if (disabledQueue is not null)
                    {
                        return new PrintDock.Platform.Linux.Repairs.CupsQueueEnableRepair(
                            provider.GetRequiredService<
                                PrintDock.Platform.Linux.Repairs.ICupsRepairController>(),
                            provider.GetRequiredService<
                                PrintDock.Core.Capabilities.ICupsInspector>(),
                            disabledQueue);
                    }

                    return null;
                }

                if (!OperatingSystem.IsWindows())
                {
                    return null;
                }

                bool spoolerImplicated = results.Any(r =>
                    (r.Id.Value == "PRINT.LOCAL_SPOOLER" || r.Id.Value == "PRINT.SERVICE_STATUS") &&
                    r.Status is PrintDock.Core.Contracts.DiagnosticStatus.Fail
                        or PrintDock.Core.Contracts.DiagnosticStatus.Warning);
                if (spoolerImplicated)
                {
                    return provider.GetService<
                        PrintDock.Platform.Windows.Repairs.SpoolerRestartRepair>();
                }

                bool connectionImplicated = results.Any(r =>
                    r.Id.Value == "PRINT.CONNECTION_EXISTS" &&
                    r.Status == PrintDock.Core.Contracts.DiagnosticStatus.Fail);
                if (connectionImplicated &&
                    PrintDock.Core.Targets.ServerTarget.TryParse(serverInput, out var server, out _) &&
                    PrintDock.Core.Targets.PrinterShareName.TryParse(shareInput, out var share, out _))
                {
                    return new PrintDock.Platform.Windows.Repairs.StaleConnectionRepair(
                        provider.GetRequiredService<
                            PrintDock.Platform.Windows.Repairs.IPrinterConnectionController>(),
                        new PrintDock.Core.Targets.SmbPrinterTarget(server!, share!));
                }

                return null;
            });
        services.AddSingleton<MainWindowViewModel>();
        App.Services = services.BuildServiceProvider();

        if (args.Length >= 2 && args[0] == "--elevated-repair")
        {
            Environment.Exit(RunElevatedRepair(App.Services, args[1]));
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>
    /// Elevated helper mode: performs exactly the one repair the user already
    /// confirmed in the non-elevated instance, then exits. No UI, no shell.
    /// </summary>
    private static int RunElevatedRepair(IServiceProvider services, string repairId)
    {
        string[] extra = Environment.GetCommandLineArgs().Skip(3).ToArray();
        IRepairAction? action = repairId switch
        {
            "WIN.SPOOLER.RESTART" => services.GetService<
                PrintDock.Platform.Windows.Repairs.SpoolerRestartRepair>(),
            "LINUX.CUPS.RESTART" => services.GetService<
                PrintDock.Platform.Linux.Repairs.CupsRestartRepair>(),
            "LINUX.CUPS.QUEUE_ENABLE" when extra.Length >= 1 =>
                new PrintDock.Platform.Linux.Repairs.CupsQueueEnableRepair(
                    services.GetRequiredService<
                        PrintDock.Platform.Linux.Repairs.ICupsRepairController>(),
                    services.GetRequiredService<PrintDock.Core.Capabilities.ICupsInspector>(),
                    extra[0]),
            _ => null,
        };
        if (action is null || action.Plan.Id.Value != repairId)
        {
            return 2;
        }

        RepairOutcome outcome = action.ExecuteAsync(CancellationToken.None)
            .GetAwaiter().GetResult();
        return outcome.Succeeded ? 0 : 1;
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
