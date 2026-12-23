using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PrintDock.Core;
using PrintDock.Core.Capabilities;
using PrintDock.Platform.Linux.Cups;
using PrintDock.Platform.Linux.Discovery;
using PrintDock.Platform.Linux.Elevation;
using PrintDock.Platform.Linux.Processes;
using PrintDock.Platform.Linux.Remote;
using PrintDock.Platform.Linux.Repairs;

namespace PrintDock.Platform.Linux;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddLinuxPlatformAdapter(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IPlatformAdapter, LinuxPlatformAdapter>();
        services.TryAddSingleton<IProcessRunner, SafeProcessRunner>();
        services.TryAddSingleton<ILinuxEnvironmentSource, LinuxEnvironmentSource>();
        services.TryAddSingleton<ILinuxCapabilityCollector, LinuxCapabilityCollector>();
        services.TryAddSingleton<ICupsSource, LpstatCupsSource>();
        services.TryAddSingleton<ICupsInspector, CupsInspector>();
        services.TryAddSingleton<IIppTransport, HttpIppTransport>();
        services.TryAddSingleton<ISmbTransport, SmbClientTransport>();
        services.TryAddSingleton<ILinuxRemoteInspector, LinuxRemoteInspector>();
        services.TryAddSingleton<PrintDock.Repairs.IElevationService, LinuxElevationService>();
        services.TryAddSingleton<ICupsRepairController, SafeCupsRepairController>();
        services.TryAddSingleton<CupsRestartRepair>();
        return services;
    }
}
