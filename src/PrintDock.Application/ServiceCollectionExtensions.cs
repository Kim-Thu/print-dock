using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace PrintDock.Application;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers PrintDock application services. The platform adapter itself is
    /// registered by the composition root (host), never by this layer.
    /// </summary>
    public static IServiceCollection AddPrintDockApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<PlatformAdapterSelector>();
        return services;
    }
}
