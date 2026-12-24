using Shuttle.Contract;

namespace Shuttle.Recall;

/// <summary>
///     The state of the `AssembleEventEnvelopeMiddleware`: assembles the `EventEnvelope` of a single domain event.
/// </summary>
public class AssembleEventEnvelopeState(Guid id, DomainEvent domainEvent, EventStreamBuilder eventStreamBuilder)
{
    public DomainEvent DomainEvent { get; } = Guard.AgainstNull(domainEvent);
    public byte[]? EventBytes { get; set; }
    public EventEnvelope? EventEnvelope { get; set; }
    public EventStreamBuilder EventStreamBuilder { get; } = Guard.AgainstNull(eventStreamBuilder);

    /// <summary>
    ///     The id of the event stream that the domain event is being saved to.
    /// </summary>
    public Guid Id { get; } = id;
}