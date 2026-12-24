using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IEventHandlerContext
{
    /// <summary>
    ///     The amount of time to wait before retrying the event.
    /// </summary>
    TimeSpan? DeferredFor { get; }

    EventEnvelope EventEnvelope { get; }

    bool HasBeenDeferred { get; }

    /// <summary>
    ///     The context of the middleware invocation that is handling the event: the event-processing middleware
    ///     (with an <see cref="EventProcessingState" />) or, for immediate consistency, the save event stream
    ///     middleware (with a <see cref="SaveEventStreamState" />).  Use it to access
    ///     <see cref="IMiddlewareContext.Features" />
    ///     or the scoped <see cref="IMiddlewareContext.ServiceProvider" />.
    /// </summary>
    /// <remarks>
    ///     Handlers should not call <see cref="IMiddlewareContext.Abort" />; use <see cref="Defer" /> to have the event
    ///     processed again.
    /// </remarks>
    IMiddlewareContext MiddlewareContext { get; }

    PrimitiveEvent PrimitiveEvent { get; }
    Projection Projection { get; }

    /// <summary>
    ///     Marks the event to be processed again after the specified delay.
    /// </summary>
    void Defer(TimeSpan? delay = null);
}

public interface IEventHandlerContext<out T> : IEventHandlerContext where T : class
{
    T Event { get; }
}