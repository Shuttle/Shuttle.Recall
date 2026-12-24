using Shuttle.Contract;

namespace Shuttle.Recall;

/// <summary>
///     The state of the `GetEventStreamMiddleware`: retrieves the events of an event stream and assembles the
///     `EventStream`.
/// </summary>
public class GetEventStreamState(Guid id, EventStreamBuilder eventStreamBuilder)
{
    public EventStream? EventStream { get; set; }
    public EventStreamBuilder EventStreamBuilder { get; } = Guard.AgainstNull(eventStreamBuilder);
    public IReadOnlyList<DomainEvent> Events { get; private set; } = [];
    public Guid Id { get; } = id;

    /// <summary>
    ///     The version of the last primitive event retrieved for the event stream.
    /// </summary>
    public int Version { get; private set; }

    /// <summary>
    ///     Sets the events retrieved for the event stream along with the version of the last one.
    /// </summary>
    public void SetEvents(IEnumerable<DomainEvent> events, int version)
    {
        Events = Guard.AgainstNull(events).ToList().AsReadOnly();
        Version = version;
    }
}