using System.Text.Json.Serialization;

namespace PrintDock.Core.Contracts;

/// <summary>Structured outcome of one diagnostic check, with its evidence.</summary>
public sealed record DiagnosticResult
{
    public DiagnosticResult(
        DiagnosticId id,
        DiagnosticStatus status,
        string summary,
        IReadOnlyList<Evidence> evidence,
        SystemError? error,
        DateTimeOffset startedAtUtc,
        TimeSpan duration,
        Guid correlationId)
    {
        Id = id;
        Status = status;
        Summary = Guard.NotNullOrWhiteSpace(summary, nameof(summary));
        Evidence = Guard.Copy(evidence, nameof(evidence));
        Error = error;
        StartedAtUtc = startedAtUtc;
        Duration = Guard.NotNegative(duration, nameof(duration));
        CorrelationId = correlationId;

        if (status == DiagnosticStatus.Pass && error is not null)
        {
            throw new ArgumentException("A passing diagnostic result cannot carry an error.", nameof(error));
        }

        if (status == DiagnosticStatus.Fail && error is null && Evidence.Count == 0)
        {
            throw new ArgumentException(
                "A failing diagnostic result needs an error or at least one evidence item.",
                nameof(evidence));
        }
    }

    public DiagnosticId Id { get; }

    public DiagnosticStatus Status { get; }

    public string Summary { get; }

    public IReadOnlyList<Evidence> Evidence { get; }

    public SystemError? Error { get; }

    public DateTimeOffset StartedAtUtc { get; }

    [JsonConverter(typeof(TimeSpanJsonConverter))]
    public TimeSpan Duration { get; }

    public Guid CorrelationId { get; }
}
