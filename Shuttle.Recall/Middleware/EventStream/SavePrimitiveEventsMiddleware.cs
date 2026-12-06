using Microsoft.Extensions.Options;
using Shuttle.Contract;
using Shuttle.Middleware;
using Shuttle.Serialization;
using Shuttle.Streams;

namespace Shuttle.Recall;

public interface ISavePrimitiveEventsMiddleware : IMiddleware<SaveEventStreamState>;

public class SavePrimitiveEventsMiddleware(IOptions<RecallOptions> recallOptions, IPrimitiveEventRepository primitiveEventRepository, ISerializer serializer, IConcurrencyExceptionSpecification concurrencyExceptionSpecification)
    : ISavePrimitiveEventsMiddleware
{
    public async Task InvokeAsync(IMiddlewareContext<SaveEventStreamState> context, MiddlewareDelegate next, CancellationToken cancellationToken = default)
    {
        var state = Guard.AgainstNull(context).State;
        var eventStream = state.EventStream;
        var eventEnvelopes = Guard.AgainstNull(state.EventEnvelopes);

        var version = -1;

        try
        {
            var primitiveEvents = new List<PrimitiveEvent>();

            foreach (var eventEnvelope in eventEnvelopes)
            {
                version = eventEnvelope.Version;

                primitiveEvents.Add(new(
                    eventStream.Id,
                    eventEnvelope.EventId,
                    version,
                    eventEnvelope.EventType,
                    await (await serializer.SerializeAsync(eventEnvelope, cancellationToken).ConfigureAwait(false)).ToBytesAsync().ConfigureAwait(false),
                    eventEnvelope.RecordedAt,
                    eventStream.CorrelationId
                ));
            }

            await primitiveEventRepository.SaveAsync(primitiveEvents, cancellationToken).ConfigureAwait(false);

            await recallOptions.Value.EventStore.PrimitiveEventsSaved.InvokeAsync(new(primitiveEvents, context), cancellationToken).ConfigureAwait(false);

            state.SetPrimitiveEvents(primitiveEvents);
        }
        catch (Exception ex)
        {
            if (concurrencyExceptionSpecification.IsSatisfiedBy(ex))
            {
                throw new EventStreamConcurrencyException(string.Format(Resources.EventStreamConcurrencyException, eventStream.Id, version), ex);
            }

            throw;
        }

        await Guard.AgainstNull(next)(cancellationToken).ConfigureAwait(false);
    }
}
