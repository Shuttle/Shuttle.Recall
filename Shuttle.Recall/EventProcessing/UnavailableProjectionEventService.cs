using Shuttle.Middleware;

namespace Shuttle.Recall;

/// <summary>
///     The `IProjectionEventService` that `AddRecall()` registers when no event processing implementation (such as
///     `UseSqlServerEventProcessing()`) has been registered. It allows the event processing middleware to be constructed,
///     so that an application that only uses the event store passes service provider validation, and throws when it is
///     used, since events cannot be processed without an implementation.
/// </summary>
/// <remarks>
///     It is registered with `TryAdd`, so an implementation that is registered before `AddRecall()` is called is kept, and
///     one that is added afterwards replaces it.
/// </remarks>
public class UnavailableProjectionEventService : IProjectionEventService
{
    public Task AcknowledgeAsync(IMiddlewareContext<EventProcessingState> context, CancellationToken cancellationToken = default)
    {
        throw Unavailable();
    }

    public Task<ProjectionEvent?> RetrieveAsync(IMiddlewareContext<EventProcessingState> context, CancellationToken cancellationToken = default)
    {
        throw Unavailable();
    }

    public Task DeferAsync(IMiddlewareContext<EventProcessingState> context, CancellationToken cancellationToken = default)
    {
        throw Unavailable();
    }

    public Task EventProcessingFailedAsync(IMiddlewareContext<EventProcessingState> context, Exception exception, CancellationToken cancellationToken = default)
    {
        throw Unavailable();
    }

    public Task HandleImmediatelyAsync(string projectionName, IReadOnlyCollection<PrimitiveEvent> primitiveEvents, Func<PrimitiveEvent, Task<bool>> handle, CancellationToken cancellationToken = default)
    {
        throw Unavailable();
    }

    private static InvalidOperationException Unavailable()
    {
        return new(Resources.ProjectionEventServiceUnavailableException);
    }
}