using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IRemoveEventStreamMiddleware : IMiddleware<RemoveEventStreamState>
{
    Task<bool> InvokeAsync(RemoveEventStreamState state, CancellationToken cancellationToken = default);
}

/// <summary>
///     Removes an event stream.
/// </summary>
public class RemoveEventStreamMiddleware(IServiceProvider serviceProvider) : Middleware<RemoveEventStreamState>(serviceProvider), IRemoveEventStreamMiddleware;
