using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PrintDock.Core;
using PrintDock.Core.Capabilities;
using PrintDock.Platform.Windows.Environment;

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
        return services;
    }
}
