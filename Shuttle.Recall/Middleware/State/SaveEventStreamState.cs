using Shuttle.Contract;

namespace Shuttle.Recall;

/// <summary>
///     The state of the `SaveEventStreamMiddleware`: assembles, and saves, the event envelopes of the events appended to
///     an event stream.
/// </summary>
public class SaveEventStreamState(EventStream eventStream, EventStreamBuilder eventStreamBuilder)
{
    public IReadOnlyList<EventEnvelope>? EventEnvelopes { get; private set; }
    public EventStream EventStream { get; } = Guard.AgainstNull(eventStream);
    public EventStreamBuilder EventStreamBuilder { get; } = Guard.AgainstNull(eventStreamBuilder);

    /// <summary>
    ///     Whether immediate consistency has been requested for this save (see
    ///     `EventStreamBuilder.WithImmediateConsistency()`).
    /// </summary>
    public bool ImmediateConsistency => EventStreamBuilder.ImmediateConsistency;

    public IReadOnlyList<PrimitiveEvent>? PrimitiveEvents { get; private set; }

    public void SetEventEnvelopes(IEnumerable<EventEnvelope> eventEnvelopes)
    {
        EventEnvelopes = Guard.AgainstNull(eventEnvelopes).ToList().AsReadOnly();
    }

    public void SetPrimitiveEvents(IEnumerable<PrimitiveEvent> primitiveEvents)
    {
        PrimitiveEvents = Guard.AgainstNull(primitiveEvents).ToList().AsReadOnly();
    }
}