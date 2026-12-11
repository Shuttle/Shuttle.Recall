using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IRemovePrimitiveEventsMiddleware : IMiddleware<RemoveEventStreamState>;

public class RemovePrimitiveEventsMiddleware(IPrimitiveEventRepository primitiveEventRepository) : IRemovePrimitiveEventsMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<RemoveEventStreamState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        await Guard.AgainstNull(primitiveEventRepository).RemoveAsync(new Query.PrimitiveEvent.Specification().AddId(Guard.AgainstNull(context).State.Id), cancellationToken).ConfigureAwait(false);

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}
