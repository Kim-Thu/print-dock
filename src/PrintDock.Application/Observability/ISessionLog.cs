namespace PrintDock.Application.Observability;

/// <summary>Sink for structured session events. One correlation id runs through a session.</summary>
public interface ISessionLog
{
    void Write(SessionLogEvent logEvent);

    IReadOnlyList<SessionLogEvent> Events { get; }
}

/// <summary>Thread-safe in-memory session log used by the report exporter and tests.</summary>
public sealed class InMemorySessionLog : ISessionLog
{
    private readonly List<SessionLogEvent> _events = new();
    private readonly object _gate = new();

    public IReadOnlyList<SessionLogEvent> Events
    {
        get
        {
            lock (_gate)
            {
                return _events.ToArray();
            }
        }
    }

    public void Write(SessionLogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        lock (_gate)
        {
            _events.Add(logEvent);
        }
    }
}
