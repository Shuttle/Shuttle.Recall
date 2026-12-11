using Shuttle.Contract;

namespace Shuttle.Recall;

/// <summary>
///     The state of the `GetEventEnvelopeMiddleware`: deserializes the `EventEnvelope`, and its domain event, of a primitive event.
/// </summary>
public class GetEventEnvelopeState(PrimitiveEvent primitiveEvent)
{
    public PrimitiveEvent PrimitiveEvent { get; } = Guard.AgainstNull(primitiveEvent);
    public EventEnvelope? EventEnvelope { get; set; }
    public DomainEvent? DomainEvent { get; set; }
}
