using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PrintDock.Application.Diagnostics;
using PrintDock.Core.Capabilities;
using PrintDock.Diagnostics.Hypotheses;
using PrintDock.Diagnostics.Network;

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
        services.TryAddSingleton<DiagnosticRunner>(provider => new DiagnosticRunner(
            provider.GetRequiredService<HostResolutionProbe>(),
            provider.GetRequiredService<ReachabilityProbe>(),
            provider.GetRequiredService<TcpProbe>(),
            provider.GetRequiredService<HypothesisEngine>(),
            provider.GetService<IEnvironmentCollector>(),
            provider.GetService<ILinuxCapabilityCollector>(),
            provider.GetService<ILocalPrintInspector>(),
            provider.GetService<ICupsInspector>(),
            provider.GetService<IRemoteShareInspector>(),
            provider.GetService<ILinuxRemoteInspector>()));
        return services;
    }
}
