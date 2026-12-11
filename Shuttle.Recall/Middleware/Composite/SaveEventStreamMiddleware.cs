using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface ISaveEventStreamMiddleware : IMiddleware<SaveEventStreamState>
{
    Task<bool> InvokeAsync(SaveEventStreamState state, CancellationToken cancellationToken = default);
}

/// <summary>
///     Saves the events appended to an event stream, and handles immediate consistency.
/// </summary>
public class SaveEventStreamMiddleware(IServiceProvider serviceProvider) : Middleware<SaveEventStreamState>(serviceProvider), ISaveEventStreamMiddleware;
