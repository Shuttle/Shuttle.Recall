using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IEventProcessingFailureMiddleware : IMiddleware<EventProcessingState>;

/// <summary>
///     The outermost middleware of the event processing: handles any exception raised by the middleware that follow it
///     by passing it to the `IProjectionEventService`, and aborts the invocation.
/// </summary>
public class EventProcessingFailureMiddleware(IProjectionEventService projectionEventService) : IEventProcessingFailureMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<EventProcessingState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        Guard.AgainstNull(context);

        try
        {
            await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            try
            {
                await Guard.AgainstNull(projectionEventService).EventProcessingFailedAsync(context, ex, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                context.Abort();
            }
        }
    }
}
