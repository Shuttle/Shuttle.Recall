using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shuttle.Contract;

namespace Shuttle.Recall;

public class EventStore(IGetEventStreamMiddleware getEventStreamMiddleware, IRemoveEventStreamMiddleware removeEventStreamMiddleware, ISaveEventStreamMiddleware saveEventStreamMiddleware, IEventMethodInvoker eventMethodInvoker, IOptions<RecallOptions> recallOptions, ILogger<EventStore>? logger = null)
    : IEventStore
{
    private readonly IEventMethodInvoker _eventMethodInvoker = Guard.AgainstNull(eventMethodInvoker);
    private readonly ILogger<EventStore> _logger = logger ?? NullLogger<EventStore>.Instance;
    private readonly RecallOptions _recallOptions = Guard.AgainstNull(Guard.AgainstNull(recallOptions).Value);

    public async Task<EventStream> GetAsync(Guid id, Action<EventStreamBuilder>? builder = null, CancellationToken cancellationToken = default)
    {
        if (id.Equals(Guid.Empty))
        {
            return new(Guid.NewGuid(), _eventMethodInvoker);
        }

        var eventStreamBuilder = new EventStreamBuilder();

        builder?.Invoke(eventStreamBuilder);

        LogMessage.EventStoreGet(_logger, id);

        await _recallOptions.Operation.InvokeAsync(new($"[GetAsync] : id = '{id}'"), cancellationToken);

        var state = new GetEventStreamState(id, eventStreamBuilder);

        await Guard.AgainstNull(getEventStreamMiddleware).InvokeAsync(state, cancellationToken).ConfigureAwait(false);

        return Guard.AgainstNull(state.EventStream);
    }

    public async Task RemoveAsync(Guid id, CancellationToken cancellationToken = default)
    {
        LogMessage.EventStoreRemove(_logger, id);

        await _recallOptions.Operation.InvokeAsync(new($"[RemoveAsync] : id = '{id}'"), cancellationToken);

        await Guard.AgainstNull(removeEventStreamMiddleware).InvokeAsync(new(id), cancellationToken).ConfigureAwait(false);
    }

    public async Task<IEnumerable<EventEnvelope>> SaveAsync(EventStream eventStream, Action<EventStreamBuilder>? builder = null, CancellationToken cancellationToken = default)
    {
        if (Guard.AgainstNull(eventStream).Removed)
        {
            await RemoveAsync(eventStream.Id, cancellationToken).ConfigureAwait(false);

            return [];
        }

        if (!eventStream.ShouldSave())
        {
            return [];
        }

        LogMessage.EventStoreSave(_logger, eventStream.Id);

        await _recallOptions.Operation.InvokeAsync(new($"[SaveAsync] : id = '{eventStream.Id}'"), cancellationToken);

        var eventStreamBuilder = new EventStreamBuilder();

        builder?.Invoke(eventStreamBuilder);

        var state = new SaveEventStreamState(eventStream, eventStreamBuilder);

        await Guard.AgainstNull(saveEventStreamMiddleware).InvokeAsync(state, cancellationToken).ConfigureAwait(false);

        return state.EventEnvelopes ?? [];
    }
}