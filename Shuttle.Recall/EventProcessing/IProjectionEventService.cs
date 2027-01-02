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
    ///     Invokes <paramref name="handle" /> for each of the events that have just been saved to an event stream, in order,
    ///     for immediate consistency.  The eventual event processor may not process the projection in the meantime, and events
    ///     that it has already processed are skipped.
    ///     When <paramref name="handle" /> returns `true` the event is recorded as handled, which the eventual event processor
    ///     uses to skip re-invoking the handler for that event while still advancing the projection's checkpoint across it.
    /// </summary>
    Task HandleImmediatelyAsync(string projectionName, IReadOnlyCollection<PrimitiveEvent> primitiveEvents, Func<PrimitiveEvent, Task<bool>> handle, CancellationToken cancellationToken = default);

    Task<ProjectionEvent?> RetrieveAsync(IMiddlewareContext<EventProcessingState> context, CancellationToken cancellationToken = default);
}