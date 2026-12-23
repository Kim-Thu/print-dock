namespace PrintDock.Diagnostics.Network;

public sealed record ProbeOptions
{
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(3);

    public static ProbeOptions Default { get; } = new();
}
