namespace PrintDock.Core.Contracts;

/// <summary>
/// One observed fact backing a diagnostic result or hypothesis.
/// <see cref="Value"/> must already be safe to log and export: credentials and
/// other secrets never enter evidence (redaction happens at the logging
/// boundary, issue #10).
/// </summary>
public sealed record Evidence
{
    public Evidence(string key, string summary, string? value, DateTimeOffset observedAtUtc)
    {
        Key = Guard.NotNullOrWhiteSpace(key, nameof(key));
        Summary = Guard.NotNullOrWhiteSpace(summary, nameof(summary));
        Value = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        ObservedAtUtc = observedAtUtc;
    }

    public string Key { get; }

    public string Summary { get; }

    public string? Value { get; }

    public DateTimeOffset ObservedAtUtc { get; }
}
