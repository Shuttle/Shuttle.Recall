using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shuttle.Contract;
using Shuttle.Middleware;
using Shuttle.Threading;

namespace Shuttle.Recall;

public interface IConfigureThreadPoolsMiddleware : IMiddleware<EventProcessorStartupState>;

/// <summary>
///     Creates the projection processor thread pool when there are projections.
/// </summary>
public class ConfigureThreadPoolsMiddleware(IOptions<RecallOptions> recallOptions, IOptions<ThreadingOptions> threadingOptions, IServiceScopeFactory serviceScopeFactory, IProcessorIdleStrategy processorIdleStrategy, IEventProcessorConfiguration eventProcessorConfiguration)
    : IConfigureThreadPoolsMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<EventProcessorStartupState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        var state = Guard.AgainstNull(context).State;

        if (Guard.AgainstNull(eventProcessorConfiguration).HasProjections)
        {
            var threadCount = Guard.AgainstNull(recallOptions).Value.EventProcessing.ProjectionThreadCount;
            var projectionCount = eventProcessorConfiguration.Projections.Count();

            if (threadCount > projectionCount)
            {
                threadCount = projectionCount;
            }

            state.ProjectionProcessorThreadPool = new ProcessorThreadPool("ProjectionProcessor", threadCount, Guard.AgainstNull(serviceScopeFactory), Guard.AgainstNull(threadingOptions).Value, Guard.AgainstNull(processorIdleStrategy));
        }

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}
