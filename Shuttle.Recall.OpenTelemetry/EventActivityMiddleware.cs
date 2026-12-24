using System.Diagnostics;
using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall.OpenTelemetry;

public interface IEventActivityMiddleware : IMiddleware<EventProcessingState>;

/// <summary>
///     Processing side: inserted before the `IHandleEventMiddleware`.  When a projection event has been retrieved, the
///     trace
///     context that was stamped on its `EventEnvelope` when it was saved is extracted and a `Consumer` activity, named
///     after
///     the event type, is started for handling the event.  The activity is current for the projection's event handler, and
///     everything after it (such as acknowledging the event), so that the handler's own spans and logs are part of the
///     trace
///     of the operation that saved the event.  No activity is started while the event processor is polling without work.
/// </summary>
public class EventActivityMiddleware : IEventActivityMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<EventProcessingState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        Guard.AgainstNull(next);

        var state = Guard.AgainstNull(context).State;
        var eventEnvelope = state.EventEnvelope;
        var projectionEvent = state.ProjectionEvent;

        if (eventEnvelope == null || projectionEvent == null)
        {
            await next(cancellationToken).ConfigureAwait(false);

            return;
        }

        var parentContext = TraceContext.ExtractContext(eventEnvelope.Headers);
        var activityName = string.IsNullOrEmpty(eventEnvelope.EventType) ? "HandleEvent" : eventEnvelope.EventType;

        using var activity = RecallTelemetry.ActivitySource.StartActivity(activityName, ActivityKind.Consumer, parentContext);

        if (activity == null)
        {
            await next(cancellationToken).ConfigureAwait(false);

            return;
        }

        TraceContext.ExtractBaggage(eventEnvelope.Headers, activity);

        activity.SetTag("recall.id", projectionEvent.PrimitiveEvent.Id.ToString());
        activity.SetTag("recall.event.id", eventEnvelope.EventId.ToString());
        activity.SetTag("recall.event.type", eventEnvelope.EventType);
        activity.SetTag("recall.event.version", eventEnvelope.Version);
        activity.SetTag("recall.projection.name", projectionEvent.Projection.Name);
        activity.SetTag("recall.projection.sequence_number", projectionEvent.Projection.SequenceNumber);

        if (projectionEvent.PrimitiveEvent.CorrelationId.HasValue)
        {
            activity.SetTag("recall.correlation_id", projectionEvent.PrimitiveEvent.CorrelationId.Value.ToString());
        }

        var features = context.Features;
        var previous = features.Get<CompositeActivityFeature>();

        features.Set(new CompositeActivityFeature(activity));

        try
        {
            await next(cancellationToken).ConfigureAwait(false);

            if (state.HasBeenDeferred)
            {
                activity.SetTag("recall.event.deferred_until", state.DeferredUntil!.Value.ToString("O"));
            }
        }
        catch (Exception ex)
        {
            CompositeActivityFeature.RecordException(activity, ex);

            throw;
        }
        finally
        {
            features.Set(previous);
        }
    }
}