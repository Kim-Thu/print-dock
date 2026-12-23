using System.Text.Json.Serialization;

namespace PrintDock.Core.Contracts;

/// <summary>
/// Outcome of executing a <see cref="RepairPlan"/>. <see cref="RepairStatus.Success"/>
/// is only valid when verification ran and passed (<see cref="Verified"/>).
/// </summary>
public sealed record RepairResult
{
    public RepairResult(
        RepairId id,
        RepairStatus status,
        string summary,
        SystemError? error,
        bool verified,
        IReadOnlyList<Evidence> evidence,
        DateTimeOffset startedAtUtc,
        TimeSpan duration,
        Guid correlationId)
    {
        if (status == RepairStatus.Success && !verified)
        {
            throw new ArgumentException(
                "A successful repair result must be verified.", nameof(verified));
        }

        if (status == RepairStatus.Success && error is not null)
        {
            throw new ArgumentException(
                "A successful repair result cannot carry an error.", nameof(error));
        }

        Id = id;
        Status = status;
        Summary = Guard.NotNullOrWhiteSpace(summary, nameof(summary));
        Error = error;
        Verified = verified;
        Evidence = Guard.Copy(evidence, nameof(evidence));
        StartedAtUtc = startedAtUtc;
        Duration = Guard.NotNegative(duration, nameof(duration));
        CorrelationId = correlationId;
    }

    public RepairId Id { get; }

    public RepairStatus Status { get; }

    public string Summary { get; }

    public SystemError? Error { get; }

    public bool Verified { get; }

    public IReadOnlyList<Evidence> Evidence { get; }

    public DateTimeOffset StartedAtUtc { get; }

    [JsonConverter(typeof(TimeSpanJsonConverter))]
    public TimeSpan Duration { get; }

    public Guid CorrelationId { get; }
}
