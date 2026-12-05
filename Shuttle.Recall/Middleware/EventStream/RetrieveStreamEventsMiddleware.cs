using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IRetrieveStreamEventsMiddleware : IMiddleware<GetEventStreamState>;

/// <summary>
///     Retrieves the primitive events of the event stream and deserializes each, using the `GetEventEnvelopeMiddleware`.
/// </summary>
public class RetrieveStreamEventsMiddleware(IGetEventEnvelopeMiddleware getEventEnvelopeMiddleware, IPrimitiveEventRepository primitiveEventRepository) : IRetrieveStreamEventsMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<GetEventStreamState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        Guard.AgainstNull(getEventEnvelopeMiddleware);

        var state = Guard.AgainstNull(context).State;
        var events = new List<DomainEvent>();
        var version = 0;

        foreach (var primitiveEvent in await Guard.AgainstNull(primitiveEventRepository).GetAsync(state.Id, cancellationToken).ConfigureAwait(false))
        {
            if (primitiveEvent.Version < version)
            {
                throw new InvalidOperationException(string.Format(Resources.InvalidEventOrderingException, primitiveEvent.Version, version));
            }

            var getEventEnvelopeState = new GetEventEnvelopeState(primitiveEvent);

            await getEventEnvelopeMiddleware.InvokeAsync(getEventEnvelopeState, cancellationToken).ConfigureAwait(false);

            events.Add(Guard.AgainstNull(getEventEnvelopeState.DomainEvent));

            version = primitiveEvent.Version;
        }

        state.Events = events;
        state.Version = version;

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}
