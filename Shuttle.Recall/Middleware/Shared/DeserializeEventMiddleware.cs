using Shuttle.Contract;
using Shuttle.Middleware;
using Shuttle.Serialization;

namespace Shuttle.Recall;

public interface IDeserializeEventMiddleware : IMiddleware<GetEventEnvelopeState>;

public class DeserializeEventMiddleware(ISerializer serializer) : IDeserializeEventMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<GetEventEnvelopeState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        var state = Guard.AgainstNull(context).State;
        var eventEnvelope = Guard.AgainstNull(state.EventEnvelope);

        await using (var stream = new MemoryStream(eventEnvelope.Event))
        {
            state.DomainEvent = new(await serializer.DeserializeAsync(Guard.AgainstNull(Type.GetType(Guard.AgainstEmpty(eventEnvelope.AssemblyQualifiedName), true, true)), stream, cancellationToken).ConfigureAwait(false), eventEnvelope.Version);
        }

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}
