using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall.Testing.Memory.Fakes;

public interface IRegisterProcessorThreadsMiddleware : IMiddleware<EventProcessorStartupState>;

/// <summary>
///     Inserted after the `IStartThreadPoolsMiddleware` to register the projection processor threads with the
///     `MemoryProjectionEventService`.
/// </summary>
public class RegisterProcessorThreadsMiddleware(MemoryProjectionEventService memoryProjectionEventService) : IRegisterProcessorThreadsMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<EventProcessorStartupState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        await Guard.AgainstNull(memoryProjectionEventService).RegisterProcessorThreadsAsync(Guard.AgainstNull(Guard.AgainstNull(context).State.ProjectionProcessorThreadPool), cancellationToken).ConfigureAwait(false);

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}
