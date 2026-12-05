using Microsoft.Extensions.Options;
using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IHandleEventMiddleware : IMiddleware<EventProcessingState>;

/// <summary>
///     Invokes the projection's handler for the event; a deferred event is passed to the `IProjectionEventService` and the
///     invocation is aborted.
/// </summary>
public class HandleEventMiddleware(IOptions<RecallOptions> recallOptions, IEventHandlerInvoker eventHandlerInvoker, IProjectionEventService projectionEventService) : IHandleEventMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<EventProcessingState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        var state = Guard.AgainstNull(context).State;

        await Guard.AgainstNull(eventHandlerInvoker).InvokeAsync(context, cancellationToken).ConfigureAwait(false);

        if (state.HasBeenDeferred)
        {
            await Guard.AgainstNull(projectionEventService).DeferAsync(context, cancellationToken).ConfigureAwait(false);

            context.Abort();

            return;
        }

        await Guard.AgainstNull(recallOptions).Value.EventProcessing.EventHandled.InvokeAsync(new(Guard.AgainstNull(state.ProjectionEvent), Guard.AgainstNull(state.EventEnvelope), context), cancellationToken).ConfigureAwait(false);

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}
