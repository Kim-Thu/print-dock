using System.Text.Json.Serialization;
using PrintDock.Core.Contracts;

namespace PrintDock.Application.Observability;

/// <summary>
/// One structured session log event, independent of any UI. Safe parameters
/// and before/after references are redacted at construction, so an event is
/// always safe to store, log and export.
/// </summary>
public sealed record SessionLogEvent
{
    public SessionLogEvent(
        DateTimeOffset timestampUtc,
        Guid correlationId,
        string component,
        string actionId,
        SessionPhase phase,
        LogStatus status,
        IReadOnlyDictionary<string, string>? safeParameters,
        SystemError? error,
        TimeSpan? duration,
        string? beforeRef,
        string? afterRef)
    {
        if (correlationId == Guid.Empty)
        {
            throw new ArgumentException("Correlation id must not be empty.", nameof(correlationId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(component);
        ArgumentException.ThrowIfNullOrWhiteSpace(actionId);
        if (duration is not null && duration < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), duration, "Duration must not be negative.");
        }

        TimestampUtc = timestampUtc;
        CorrelationId = correlationId;
        Component = component.Trim();
        ActionId = actionId.Trim();
        Phase = phase;
        Status = status;
        SafeParameters = safeParameters is null
            ? new Dictionary<string, string>()
            : Redactor.RedactParameters(safeParameters);
        Error = error;
        Duration = duration;
        BeforeRef = string.IsNullOrWhiteSpace(beforeRef) ? null : Redactor.RedactText(beforeRef.Trim());
        AfterRef = string.IsNullOrWhiteSpace(afterRef) ? null : Redactor.RedactText(afterRef.Trim());
    }

    public DateTimeOffset TimestampUtc { get; }

    public Guid CorrelationId { get; }

    public string Component { get; }

    public string ActionId { get; }

    public SessionPhase Phase { get; }

    public LogStatus Status { get; }

    public IReadOnlyDictionary<string, string> SafeParameters { get; }

    public SystemError? Error { get; }

    [JsonConverter(typeof(TimeSpanJsonConverter))]
    public TimeSpan? Duration { get; }

    public string? BeforeRef { get; }

    public string? AfterRef { get; }
}
