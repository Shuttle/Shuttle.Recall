using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IGetEventStreamMiddleware : IMiddleware<GetEventStreamState>
{
    Task<bool> InvokeAsync(GetEventStreamState state, CancellationToken cancellationToken = default);
}

/// <summary>
///     Retrieves the events of an event stream and assembles the `EventStream`.
/// </summary>
public class GetEventStreamMiddleware(IServiceProvider serviceProvider) : Middleware<GetEventStreamState>(serviceProvider), IGetEventStreamMiddleware;
