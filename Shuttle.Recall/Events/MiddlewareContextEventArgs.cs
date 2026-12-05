using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall;

/// <summary>
///     The base of the event arguments that are raised within a middleware invocation.
/// </summary>
public class MiddlewareContextEventArgs(IMiddlewareContext context)
{
    public IMiddlewareContext Context { get; } = Guard.AgainstNull(context);
}
