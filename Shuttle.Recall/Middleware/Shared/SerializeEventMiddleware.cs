using Shuttle.Contract;
using Shuttle.Middleware;
using Shuttle.Serialization;
using Shuttle.Streams;

namespace Shuttle.Recall;

public interface ISerializeEventMiddleware : IMiddleware<AssembleEventEnvelopeState>;

public class SerializeEventMiddleware(ISerializer serializer) : ISerializeEventMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<AssembleEventEnvelopeState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        var state = Guard.AgainstNull(context).State;

        state.EventBytes = await (await serializer.SerializeAsync(state.DomainEvent.Event, cancellationToken).ConfigureAwait(false)).ToBytesAsync().ConfigureAwait(false);

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}
