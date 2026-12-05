using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IEventProcessorStartupMiddleware : IMiddleware<EventProcessorStartupState>
{
    Task<bool> InvokeAsync(EventProcessorStartupState state, CancellationToken cancellationToken = default);
}

/// <summary>
///     Starts the event processor: configures, and starts, the projection processor thread pool.
/// </summary>
public class EventProcessorStartupMiddleware(IServiceProvider serviceProvider) : Middleware<EventProcessorStartupState>(serviceProvider), IEventProcessorStartupMiddleware;
