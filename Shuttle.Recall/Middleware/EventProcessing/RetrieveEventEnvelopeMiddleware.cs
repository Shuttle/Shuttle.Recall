using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IRetrieveEventEnvelopeMiddleware : IMiddleware<EventProcessingState>;

/// <summary>
///     Deserializes the `EventEnvelope`, and its domain event, of the projection event, using the `GetEventEnvelopeMiddleware`.
/// </summary>
public class RetrieveEventEnvelopeMiddleware(IGetEventEnvelopeMiddleware getEventEnvelopeMiddleware) : IRetrieveEventEnvelopeMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<EventProcessingState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        var state = Guard.AgainstNull(context).State;
        var projectionEvent = Guard.AgainstNull(state.ProjectionEvent);
        var getEventEnvelopeState = new GetEventEnvelopeState(projectionEvent.PrimitiveEvent);

        await Guard.AgainstNull(getEventEnvelopeMiddleware).InvokeAsync(getEventEnvelopeState, cancellationToken).ConfigureAwait(false);

        state.EventEnvelope = Guard.AgainstNull(getEventEnvelopeState.EventEnvelope);
        state.DomainEvent = Guard.AgainstNull(getEventEnvelopeState.DomainEvent);

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}
