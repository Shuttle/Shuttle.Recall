using Shuttle.Contract;

namespace Shuttle.Recall;

/// <summary>
///     The state of the `GetEventStreamMiddleware`: retrieves the events of an event stream and assembles the `EventStream`.
/// </summary>
public class GetEventStreamState(Guid id, EventStreamBuilder eventStreamBuilder)
{
    public Guid Id { get; } = id;
    public EventStreamBuilder EventStreamBuilder { get; } = Guard.AgainstNull(eventStreamBuilder);
    public List<DomainEvent> Events { get; set; } = [];
    public int Version { get; set; }
    public EventStream? EventStream { get; set; }
}
