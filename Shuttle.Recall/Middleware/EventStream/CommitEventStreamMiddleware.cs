using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface ICommitEventStreamMiddleware : IMiddleware<SaveEventStreamState>;

/// <summary>
///     Moves the events appended to the event stream into its committed events.
/// </summary>
public class CommitEventStreamMiddleware : ICommitEventStreamMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<SaveEventStreamState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        Guard.AgainstNull(context).State.EventStream.Commit();

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}
