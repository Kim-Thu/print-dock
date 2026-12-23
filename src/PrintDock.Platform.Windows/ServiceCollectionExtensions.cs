using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PrintDock.Core;
using PrintDock.Core.Capabilities;
using PrintDock.Platform.Windows.Elevation;
using PrintDock.Platform.Windows.Environment;
using PrintDock.Platform.Windows.Printing;
using PrintDock.Platform.Windows.Repairs;

namespace PrintDock.Platform.Windows;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddWindowsPlatformAdapter(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IPlatformAdapter, WindowsPlatformAdapter>();
        services.TryAddSingleton<IWindowsEnvironmentSource, WindowsEnvironmentSource>();
        services.TryAddSingleton<IEnvironmentCollector>(provider =>
            new WindowsEnvironmentCollector(
                provider.GetRequiredService<IWindowsEnvironmentSource>(),
                typeof(WindowsPlatformAdapter).Assembly.GetName().Version?.ToString() ?? "0.0.0"));
        services.TryAddSingleton<IWindowsPrintSource, Win32PrintSource>();
        services.TryAddSingleton<ILocalPrintInspector, WindowsLocalPrintInspector>();
        services.TryAddSingleton<IWindowsRemoteShareSource, Win32RemoteShareSource>();
        services.TryAddSingleton<IRemoteShareInspector, WindowsRemoteShareInspector>();
        services.TryAddSingleton<PrintDock.Repairs.IElevationService, WindowsElevationService>();
        services.TryAddSingleton<IWindowsServiceController, ScmServiceController>();
        services.TryAddSingleton<SpoolerRestartRepair>();
        services.TryAddSingleton<IPrinterConnectionController, WinspoolConnectionController>();
        return services;
    }
}
