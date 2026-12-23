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
        services.AddSingleton<Func<IRepairAction?>>(provider => () =>
            OperatingSystem.IsWindows()
                ? provider.GetService<PrintDock.Platform.Windows.Repairs.SpoolerRestartRepair>()
                : null);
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
        Func<IRepairAction?> factory = services.GetRequiredService<Func<IRepairAction?>>();
        IRepairAction? action = factory();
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
