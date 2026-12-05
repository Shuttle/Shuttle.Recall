using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IStartThreadPoolsMiddleware : IMiddleware<EventProcessorStartupState>;

public class StartThreadPoolsMiddleware : IStartThreadPoolsMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<EventProcessorStartupState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        var threadPool = Guard.AgainstNull(context).State.ProjectionProcessorThreadPool;

        if (threadPool != null)
        {
            await threadPool.StartAsync(cancellationToken).ConfigureAwait(false);
        }

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}
