using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IAssembleEventEnvelopesMiddleware : IMiddleware<SaveEventStreamState>;

/// <summary>
///     Assembles the `EventEnvelope` of each event appended to the event stream, using the
///     `AssembleEventEnvelopeMiddleware`.
/// </summary>
public class AssembleEventEnvelopesMiddleware(IAssembleEventEnvelopeMiddleware assembleEventEnvelopeMiddleware) : IAssembleEventEnvelopesMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<SaveEventStreamState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        Guard.AgainstNull(assembleEventEnvelopeMiddleware);

        var state = Guard.AgainstNull(context).State;
        var eventEnvelopes = new List<EventEnvelope>();

        foreach (var appendedEvent in state.EventStream.GetEvents())
        {
            var assembleEventEnvelopeState = new AssembleEventEnvelopeState(state.EventStream.Id, appendedEvent, state.EventStreamBuilder);

            await assembleEventEnvelopeMiddleware.InvokeAsync(assembleEventEnvelopeState, cancellationToken).ConfigureAwait(false);

            eventEnvelopes.Add(Guard.AgainstNull(assembleEventEnvelopeState.EventEnvelope));
        }

        state.SetEventEnvelopes(eventEnvelopes);

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}