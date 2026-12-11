using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IEventProcessingMiddleware : IMiddleware<EventProcessingState>
{
    Task<bool> InvokeAsync(EventProcessingState state, CancellationToken cancellationToken = default);
}

/// <summary>
///     Retrieves the next projection event, handles it, and acknowledges it.
/// </summary>
public class EventProcessingMiddleware(IServiceProvider serviceProvider) : Middleware<EventProcessingState>(serviceProvider), IEventProcessingMiddleware;
