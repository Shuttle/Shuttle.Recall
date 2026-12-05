using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IAcknowledgeEventMiddleware : IMiddleware<EventProcessingState>;

public class AcknowledgeEventMiddleware(IProjectionEventService projectionEventService) : IAcknowledgeEventMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<EventProcessingState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        await Guard.AgainstNull(projectionEventService).AcknowledgeAsync(Guard.AgainstNull(context), cancellationToken).ConfigureAwait(false);

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}
