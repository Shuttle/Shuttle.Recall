using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shuttle.Contract;
using Shuttle.Middleware;

namespace Shuttle.Recall;

public interface IImmediateConsistencyMiddleware : IMiddleware<SaveEventStreamState>;

/// <summary>
///     Invokes the handlers of the projections that are configured for immediate consistency against the events that
///     have just been saved.
/// </summary>
public class ImmediateConsistencyMiddleware(IOptions<RecallOptions> recallOptions, IEventHandlerInvoker eventHandlerInvoker, IEventProcessorConfiguration eventProcessorConfiguration) : IImmediateConsistencyMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<SaveEventStreamState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        await HandleAsync(Guard.AgainstNull(context), cancellationToken).ConfigureAwait(false);

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleAsync(IMiddlewareContext<SaveEventStreamState> context, CancellationToken cancellationToken)
    {
        var options = Guard.AgainstNull(Guard.AgainstNull(recallOptions).Value);
        var immediateConsistency = options.EventProcessing.ImmediateConsistency;
        var state = context.State;
        var immediateConsistencyRequested = state.ImmediateConsistency;

        // A save can opt into immediate consistency for itself via 'EventStreamBuilder.WithImmediateConsistency()',
        // even while the feature is not enabled by default (see 'ImmediateConsistencyOptions.Enabled').
        if (!immediateConsistency.Enabled && !immediateConsistencyRequested)
        {
            return;
        }

        // When immediate consistency has been explicitly requested for this save, it applies to every registered
        // projection regardless of 'ImmediateConsistencyOptions.IncludedProjections'/'ExcludedProjections'.
        // Otherwise, 'IncludedProjections' names the target projections directly; if not set, every registered
        // projection is a candidate, less any named in 'ExcludedProjections'. See RecallOptionsValidator for the
        // mutual exclusivity check.
        var projections = Guard.AgainstNull(eventProcessorConfiguration).Projections;
        var projectionNames = immediateConsistencyRequested
            ? projections
                .Select(projectionConfiguration => projectionConfiguration.Name)
                .ToList()
            : immediateConsistency.IncludedProjections.Count > 0
                ? immediateConsistency.IncludedProjections
                : projections
                    .Select(projectionConfiguration => projectionConfiguration.Name)
                    .Where(name => !immediateConsistency.ExcludedProjections.Contains(name))
                    .ToList();

        if (projectionNames.Count == 0)
        {
            return;
        }

        var serviceProvider = context.ServiceProvider;
        var eventEnvelopes = Guard.AgainstNull(state.EventEnvelopes);

        // By this point the 'ICommitEventStreamMiddleware' has already moved the appended events into the event
        // stream's committed collection, so they must be retrieved as 'Committed', not the default 'Appended'.
        var domainEvents = state.EventStream.GetEvents(EventStream.EventRegistrationType.Committed).ToList();
        var primitiveEvents = Guard.AgainstNull(state.PrimitiveEvents);

        var projectionEventService = serviceProvider.GetService<IProjectionEventService>();

        if (projectionEventService is null or UnavailableProjectionEventService)
        {
            throw new ApplicationException(Resources.ImmediateConsistencyProjectionEventServiceException);
        }

        foreach (var projectionName in projectionNames)
        {
            var projectionConfiguration = projections.FirstOrDefault(item => item.Name.Equals(projectionName));
            var projectionPrimitiveEvents = new List<PrimitiveEvent>();

            foreach (var primitiveEvent in primitiveEvents)
            {
                var eventEnvelope = eventEnvelopes.SingleOrDefault(item => item.Version == primitiveEvent.Version);
                var domainEvent = domainEvents.SingleOrDefault(item => item.Version == primitiveEvent.Version);

                if (eventEnvelope != null && domainEvent != null && (projectionConfiguration == null || projectionConfiguration.HandlesEventType(domainEvent.Event.GetType())))
                {
                    projectionPrimitiveEvents.Add(primitiveEvent);
                }
            }

            if (projectionPrimitiveEvents.Count == 0)
            {
                continue;
            }

            var settled = new HashSet<PrimitiveEvent>();
            PrimitiveEvent? previous = null;

            try
            {
                await projectionEventService.HandleImmediatelyAsync(projectionName, projectionPrimitiveEvents, async primitiveEvent =>
                {
                    // the previous event has been recorded as handled once the next one is attempted
                    if (previous != null)
                    {
                        settled.Add(previous);
                    }

                    previous = primitiveEvent;

                    try
                    {
                        return await Guard.AgainstNull(eventHandlerInvoker).InvokeImmediateAsync(context, new(projectionName, 0), eventEnvelopes.Single(item => item.Version == primitiveEvent.Version), domainEvents.Single(item => item.Version == primitiveEvent.Version).Event, primitiveEvent, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        settled.Add(primitiveEvent);

                        await FailedAsync(primitiveEvent, ex).ConfigureAwait(false);

                        return false;
                    }
                }, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // e.g. the projection could not be locked: the events that have not been handled, or recorded as such, are left to the eventual event processor
                foreach (var primitiveEvent in projectionPrimitiveEvents.Where(item => !settled.Contains(item)))
                {
                    await FailedAsync(primitiveEvent, ex).ConfigureAwait(false);
                }
            }

            continue;

            async Task FailedAsync(PrimitiveEvent primitiveEvent, Exception exception)
            {
                await options.EventProcessing.ImmediateConsistencyFailed.InvokeAsync(new(projectionName, primitiveEvent, exception, context), cancellationToken).ConfigureAwait(false);
            }
        }
    }
}