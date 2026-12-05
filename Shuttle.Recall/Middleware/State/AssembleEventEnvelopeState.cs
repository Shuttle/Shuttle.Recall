using Shuttle.Contract;

namespace Shuttle.Recall;

/// <summary>
///     The state of the `AssembleEventEnvelopeMiddleware`: assembles the `EventEnvelope` of a single domain event.
/// </summary>
public class AssembleEventEnvelopeState(DomainEvent domainEvent, EventStreamBuilder eventStreamBuilder)
{
    public DomainEvent DomainEvent { get; } = Guard.AgainstNull(domainEvent);
    public EventStreamBuilder EventStreamBuilder { get; } = Guard.AgainstNull(eventStreamBuilder);
    public byte[]? EventBytes { get; set; }
    public EventEnvelope? EventEnvelope { get; set; }
}
