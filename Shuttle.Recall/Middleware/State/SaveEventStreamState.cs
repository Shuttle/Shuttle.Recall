using Shuttle.Contract;

namespace Shuttle.Recall;

/// <summary>
///     The state of the `SaveEventStreamMiddleware`: assembles, and saves, the event envelopes of the events appended to an event stream.
/// </summary>
public class SaveEventStreamState(EventStream eventStream, EventStreamBuilder eventStreamBuilder)
{
    public EventStream EventStream { get; } = Guard.AgainstNull(eventStream);
    public EventStreamBuilder EventStreamBuilder { get; } = Guard.AgainstNull(eventStreamBuilder);

    /// <summary>
    ///     Whether immediate consistency has been requested for this save (see `EventStreamBuilder.WithImmediateConsistency()`).
    /// </summary>
    public bool ImmediateConsistency { get; set; } = eventStreamBuilder.ImmediateConsistency;

    public List<EventEnvelope>? EventEnvelopes { get; set; }
    public List<PrimitiveEvent>? PrimitiveEvents { get; set; }
}
