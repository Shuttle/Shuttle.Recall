using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall;

public class EventHandledEventArgs(ProjectionEvent projectionEvent, EventEnvelope eventEnvelope, IMiddlewareContext context) : MiddlewareContextEventArgs(context)
{
    public EventEnvelope EventEnvelope { get; } = Guard.AgainstNull(eventEnvelope);
    public ProjectionEvent ProjectionEvent { get; } = Guard.AgainstNull(projectionEvent);
}
