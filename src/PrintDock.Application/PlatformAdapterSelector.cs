using PrintDock.Core;

namespace PrintDock.Application;

/// <summary>
/// Selects the registered platform adapter for a platform. The composition root
/// registers exactly one adapter (the host OS); tests register fakes.
/// </summary>
public sealed class PlatformAdapterSelector
{
    private readonly IReadOnlyDictionary<PlatformKind, IPlatformAdapter> _adapters;

    public PlatformAdapterSelector(IEnumerable<IPlatformAdapter> adapters)
    {
        ArgumentNullException.ThrowIfNull(adapters);

        Dictionary<PlatformKind, IPlatformAdapter> byPlatform = new();
        foreach (IPlatformAdapter adapter in adapters)
        {
            if (!byPlatform.TryAdd(adapter.Platform, adapter))
            {
                throw new InvalidOperationException(
                    $"Multiple platform adapters registered for {adapter.Platform}.");
            }
        }

        _adapters = byPlatform;
    }

    public IPlatformAdapter Select(PlatformKind platform)
    {
        return _adapters.TryGetValue(platform, out IPlatformAdapter? adapter)
            ? adapter
            : throw new InvalidOperationException(
                $"No platform adapter registered for {platform}.");
    }

    public IPlatformAdapter SelectCurrent()
    {
        if (OperatingSystem.IsWindows())
        {
            return Select(PlatformKind.Windows);
        }

        if (OperatingSystem.IsLinux())
        {
            return Select(PlatformKind.Linux);
        }

        throw new PlatformNotSupportedException(
            "PrintDock supports Windows and Linux only.");
    }
}
