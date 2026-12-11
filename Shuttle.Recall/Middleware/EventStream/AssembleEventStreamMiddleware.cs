using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IAssembleEventStreamMiddleware : IMiddleware<GetEventStreamState>;

public class AssembleEventStreamMiddleware(IEventMethodInvoker eventMethodInvoker) : IAssembleEventStreamMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<GetEventStreamState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        var state = Guard.AgainstNull(context).State;

        state.EventStream = new(state.Id, state.Version, Guard.AgainstNull(eventMethodInvoker), state.Events);

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}
