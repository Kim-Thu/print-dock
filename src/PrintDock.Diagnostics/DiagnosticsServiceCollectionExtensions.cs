using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PrintDock.Diagnostics.Hypotheses;
using PrintDock.Diagnostics.Network;

namespace PrintDock.Diagnostics;

public static class DiagnosticsServiceCollectionExtensions
{
    public static IServiceCollection AddPrintDockDiagnostics(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IHostResolver, DnsHostResolver>();
        services.TryAddSingleton<ITcpConnector, TcpClientConnector>();
        services.TryAddSingleton<IPingSender, SystemPingSender>();
        services.TryAddSingleton<HostResolutionProbe>();
        services.TryAddSingleton<ReachabilityProbe>();
        services.TryAddSingleton<TcpProbe>();
        services.TryAddSingleton<HypothesisEngine>();
        return services;
    }
}
