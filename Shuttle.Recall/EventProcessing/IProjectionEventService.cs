using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IProjectionEventService
{
    Task AcknowledgeAsync(IMiddlewareContext<EventProcessingState> context, CancellationToken cancellationToken = default);
    Task DeferAsync(IMiddlewareContext<EventProcessingState> context, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Invoked when the processing of a projection event failed. The `ProjectionEvent` of the state is `null` when the
    ///     failure occurred before a projection event was retrieved.
    /// </summary>
    Task EventProcessingFailedAsync(IMiddlewareContext<EventProcessingState> context, Exception exception, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Records that <paramref name="projectionName" /> has already handled the event identified by
    ///     <paramref name="eventId" />, via immediate consistency. The eventual event processor uses this to skip
    ///     re-invoking the handler for that event while still advancing the projection's checkpoint across it.
    /// </summary>
    Task ProjectionEventHandledAsync(string projectionName, Guid eventId, CancellationToken cancellationToken = default);

    Task<ProjectionEvent?> RetrieveAsync(IMiddlewareContext<EventProcessingState> context, CancellationToken cancellationToken = default);
}