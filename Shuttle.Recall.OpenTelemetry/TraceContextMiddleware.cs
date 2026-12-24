using System.Diagnostics;
using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall.OpenTelemetry;

public interface ITraceContextMiddleware : IMiddleware<AssembleEventEnvelopeState>;

/// <summary>
///     Save side: inserted after the `ICreateEventEnvelopeMiddleware`.  The `EventEnvelope` of the event that is being
///     saved
///     now exists, so it is stamped with the trace context that is current (the `SaveEventStreamMiddleware` activity,
///     which
///     is itself a child of an ambient activity such as an ASP.NET Core request, if there is one).  A projection that
///     processes the event later on, in any process, continues the same trace.  The envelope receives its own copy of the
///     `EventStreamBuilder` headers, so that the builder's headers are left as they are.
/// </summary>
public class TraceContextMiddleware : ITraceContextMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<AssembleEventEnvelopeState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        var eventEnvelope = Guard.AgainstNull(context).State.EventEnvelope;
        var activity = Activity.Current;

        if (eventEnvelope != null && activity != null)
        {
            eventEnvelope.Headers = [.. eventEnvelope.Headers];

            TraceContext.Inject(eventEnvelope.Headers, activity);
        }

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}