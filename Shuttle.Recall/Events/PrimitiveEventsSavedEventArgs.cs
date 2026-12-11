using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall;

public class PrimitiveEventsSavedEventArgs(IEnumerable<PrimitiveEvent> primitiveEvents, IMiddlewareContext context) : MiddlewareContextEventArgs(context)
{
    public IEnumerable<PrimitiveEvent> PrimitiveEvents { get; } = Guard.AgainstNull(primitiveEvents);
}
