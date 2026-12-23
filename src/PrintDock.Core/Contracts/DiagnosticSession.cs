namespace PrintDock.Core.Contracts;

/// <summary>
/// One diagnostic run. <see cref="Id"/> is the correlation id shared by every
/// result, log line and report produced by the session (issue #10).
/// </summary>
public sealed record DiagnosticSession
{
    public DiagnosticSession(
        Guid id,
        PlatformKind platform,
        DateTimeOffset startedAtUtc,
        DateTimeOffset? completedAtUtc,
        IReadOnlyList<DiagnosticResult> results,
        IReadOnlyList<Hypothesis> hypotheses)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Session id must not be empty.", nameof(id));
        }

        if (completedAtUtc is not null && completedAtUtc < startedAtUtc)
        {
            throw new ArgumentException("Session cannot complete before it starts.", nameof(completedAtUtc));
        }

        Id = id;
        Platform = platform;
        StartedAtUtc = startedAtUtc;
        CompletedAtUtc = completedAtUtc;
        Results = Guard.Copy(results, nameof(results));
        Hypotheses = Guard.Copy(hypotheses, nameof(hypotheses));
    }

    public Guid Id { get; }

    public PlatformKind Platform { get; }

    public DateTimeOffset StartedAtUtc { get; }

    public DateTimeOffset? CompletedAtUtc { get; }

    public IReadOnlyList<DiagnosticResult> Results { get; }

    public IReadOnlyList<Hypothesis> Hypotheses { get; }
}
