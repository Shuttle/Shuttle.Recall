using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IRetrieveProjectionEventMiddleware : IMiddleware<EventProcessingState>;

/// <summary>
///     Retrieves the next projection event from the `IProjectionEventService`; the invocation is aborted when there is none.
/// </summary>
public class RetrieveProjectionEventMiddleware(IProjectionEventService projectionEventService) : IRetrieveProjectionEventMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<EventProcessingState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        var state = Guard.AgainstNull(context).State;
        var projectionEvent = await Guard.AgainstNull(projectionEventService).RetrieveAsync(context, cancellationToken).ConfigureAwait(false);

        if (projectionEvent == null)
        {
            context.Abort();

            return;
        }

        state.WorkPerformed = true;
        state.ProjectionEvent = projectionEvent;

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}
