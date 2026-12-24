using System.Diagnostics;
using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall.OpenTelemetry;

/// <summary>
///     Inserted as the first middleware of a Recall composite middleware (see `RecallBuilder.AddOpenTelemetry()`): wraps
///     the
///     invocation of the rest of the chain in an `Activity` named after the composite middleware.  Since the activity is
///     started from within the chain (rather than from an event handler, whose changes to the ambient context do not flow
///     back to the caller), it is `Activity.Current` for every middleware that follows.  As a result, the trace context
///     that the `TraceContextMiddleware` writes to the event envelopes of a saved event stream is that of the
///     `SaveEventStreamMiddleware` activity, which is therefore the parent of each projection's event activity.
/// </summary>
/// <param name="name">The name of the activity: the composite middleware's type name.</param>
/// <param name="kind">The kind of the activity.</param>
public class CompositeActivityMiddleware(string name, ActivityKind kind = ActivityKind.Internal) : IMiddleware<object>
{
    private readonly string _name = Guard.AgainstEmpty(name);

    public async Task InvokeAsync(IMiddlewareContext<object> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        Guard.AgainstNull(context);
        Guard.AgainstNull(next);

        using var activity = RecallTelemetry.ActivitySource.StartActivity(_name, kind);

        if (activity == null)
        {
            await next(cancellationToken).ConfigureAwait(false);

            return;
        }

        SetStreamTags(activity, context.State);

        var features = context.Features;
        var previous = features.Get<CompositeActivityFeature>();

        features.Set(new CompositeActivityFeature(activity));

        try
        {
            await next(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            CompositeActivityFeature.RecordException(activity, ex);

            throw;
        }
        finally
        {
            if (context.State is SaveEventStreamState { EventEnvelopes: { } eventEnvelopes })
            {
                activity.SetTag("recall.events.count", eventEnvelopes.Count);
            }

            features.Set(previous);
        }
    }

    private static void SetStreamTags(Activity activity, object state)
    {
        switch (state)
        {
            case SaveEventStreamState saveEventStreamState:
            {
                activity.SetTag("recall.id", saveEventStreamState.EventStream.Id.ToString());
                activity.SetTag("recall.event_stream.version", saveEventStreamState.EventStream.Version);

                if (saveEventStreamState.EventStream.CorrelationId.HasValue)
                {
                    activity.SetTag("recall.correlation_id", saveEventStreamState.EventStream.CorrelationId.Value.ToString());
                }

                break;
            }
            case GetEventStreamState getEventStreamState:
            {
                activity.SetTag("recall.id", getEventStreamState.Id.ToString());
                break;
            }
            case RemoveEventStreamState removeEventStreamState:
            {
                activity.SetTag("recall.id", removeEventStreamState.Id.ToString());
                break;
            }
        }
    }
}