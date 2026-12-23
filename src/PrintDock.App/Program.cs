using Avalonia;
using Microsoft.Extensions.DependencyInjection;
using PrintDock.Application;
using PrintDock.Diagnostics;
using PrintDock.Platform.Linux;
using PrintDock.Platform.Windows;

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
        services.AddSingleton<MainWindowViewModel>();
        App.Services = services.BuildServiceProvider();

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
