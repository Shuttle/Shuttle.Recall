using Shuttle.Contract;
using Shuttle.Middleware;
using Shuttle.Serialization;

namespace Shuttle.Recall;

public interface IDeserializeEventEnvelopeMiddleware : IMiddleware<GetEventEnvelopeState>;

public class DeserializeEventEnvelopeMiddleware(ISerializer serializer) : IDeserializeEventEnvelopeMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<GetEventEnvelopeState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        var state = Guard.AgainstNull(context).State;

        EventEnvelope eventEnvelope;

        using (var stream = new MemoryStream(state.PrimitiveEvent.EventEnvelope))
        {
            eventEnvelope = (EventEnvelope)await serializer.DeserializeAsync(typeof(EventEnvelope), stream, cancellationToken).ConfigureAwait(false);
        }

        state.EventEnvelope = eventEnvelope;

        eventEnvelope.AcceptInvariants();

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}
