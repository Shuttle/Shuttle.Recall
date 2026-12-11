using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall;

public class ImmediateConsistencyFailedEventArgs(string projectionName, PrimitiveEvent primitiveEvent, Exception exception, IMiddlewareContext context) : MiddlewareContextEventArgs(context)
{
    public Exception Exception { get; } = Guard.AgainstNull(exception);
    public PrimitiveEvent PrimitiveEvent { get; } = Guard.AgainstNull(primitiveEvent);
    public string ProjectionName { get; } = Guard.AgainstEmpty(projectionName);
}
