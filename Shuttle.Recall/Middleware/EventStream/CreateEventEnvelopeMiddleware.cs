using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface ICreateEventEnvelopeMiddleware : IMiddleware<AssembleEventEnvelopeState>;

/// <summary>
///     Creates the `EventEnvelope` of the serialized domain event.
/// </summary>
public class CreateEventEnvelopeMiddleware : ICreateEventEnvelopeMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<AssembleEventEnvelopeState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        var state = Guard.AgainstNull(context).State;
        var domainEvent = state.DomainEvent;
        var domainEventType = Guard.AgainstNull(domainEvent.Event.GetType());

        state.EventEnvelope = new()
        {
            Event = Guard.AgainstNull(state.EventBytes),
            EventType = Guard.AgainstEmpty(domainEventType.FullName),
            Version = domainEvent.Version,
            AssemblyQualifiedName = Guard.AgainstEmpty(domainEventType.AssemblyQualifiedName),
            Headers = state.EventStreamBuilder.Headers
        };

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}
