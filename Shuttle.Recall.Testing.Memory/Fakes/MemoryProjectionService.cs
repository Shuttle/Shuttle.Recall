using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shuttle.Contract;
using Shuttle.Middleware;
using Shuttle.Threading;

namespace Shuttle.Recall.Testing.Memory.Fakes;

/// <summary>
///     This is a naive implementation of a projection service in that we only have the 'recall-fixture' projection to
///     worry about.
/// </summary>
public class MemoryProjectionEventService(IOptions<RecallOptions> recallOptions, IPrimitiveEventStore primitiveEventStore, IEventProcessorConfiguration eventProcessorConfiguration, ILogger<MemoryProjectionEventService>? logger = null)
    : IProjectionEventService
{
    private readonly IEventProcessorConfiguration _eventProcessorConfiguration = Guard.AgainstNull(eventProcessorConfiguration);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly ILogger<MemoryProjectionEventService> _logger = logger ?? NullLogger<MemoryProjectionEventService>.Instance;
    private readonly IPrimitiveEventStore _primitiveEventStore = Guard.AgainstNull(primitiveEventStore);
    private readonly List<ProjectionExecutionContext> _projectionExecutionContexts = [];
    private readonly RecallOptions _recallOptions = Guard.AgainstNull(Guard.AgainstNull(recallOptions).Value);
    private int[] _managedThreadIds = [];
    private int _roundRobinIndex;

    public async Task<ProjectionEvent?> RetrieveAsync(IMiddlewareContext<EventProcessingState> context, CancellationToken cancellationToken = default)
    {
        var processorThreadManagedThreadId = Guard.AgainstNull(context).State.ProcessorThreadManagedThreadId;

        if (_projectionExecutionContexts.Count == 0)
        {
            return null;
        }

        for (var i = 0; i < _projectionExecutionContexts.Count; i++)
        {
            await _lock.WaitAsync(cancellationToken);

            ProjectionExecutionContext projectionExecutionContext;

            try
            {
                var currentIndex = (_roundRobinIndex + i) % _projectionExecutionContexts.Count;
                projectionExecutionContext = _projectionExecutionContexts[currentIndex];

                if (projectionExecutionContext.IsBackingOff())
                {
                    continue;
                }
            }
            finally
            {
                _lock.Release();
            }

            await projectionExecutionContext.Lock.WaitAsync(cancellationToken);

            try
            {
                if (projectionExecutionContext.IsEmpty)
                {
                    await GetProjectionJournalAsync(projectionExecutionContext);
                }

                if (projectionExecutionContext.IsEmpty)
                {
                    projectionExecutionContext.Backoff();
                    continue;
                }

                projectionExecutionContext.Resume();

                var primitiveEvent = projectionExecutionContext.RetrievePrimitiveEvent(processorThreadManagedThreadId);

                if (primitiveEvent != null)
                {
                    return new(projectionExecutionContext.Projection, primitiveEvent);
                }
            }
            finally
            {
                projectionExecutionContext.Lock.Release();
            }
        }

        _roundRobinIndex = (_roundRobinIndex + 1) % _projectionExecutionContexts.Count;

        return null;
    }

    public async Task DeferAsync(IMiddlewareContext<EventProcessingState> context, CancellationToken cancellationToken = default)
    {
        var projectionEvent = Guard.AgainstNull(Guard.AgainstNull(context).State.ProjectionEvent);
        var deferredUntil = context.State.DeferredUntil;

        if (!deferredUntil.HasValue)
        {
            return;
        }

        await _lock.WaitAsync(cancellationToken);

        try
        {
            _projectionExecutionContexts.First(item => item.Projection.Name == projectionEvent.Projection.Name).Backoff(deferredUntil);
        }
        finally
        {
            _lock.Release();
        }
    }

    public Task EventProcessingFailedAsync(IMiddlewareContext<EventProcessingState> context, Exception exception, CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }

    // This naive implementation does not track immediately-handled events, so the eventual event processor will
    // simply re-invoke the handler for this projection/event pair -- harmless for the fixtures that use it.
    public async Task HandleImmediatelyAsync(string projectionName, IReadOnlyCollection<PrimitiveEvent> primitiveEvents, Func<PrimitiveEvent, Task<bool>> handle, CancellationToken cancellationToken = default)
    {
        foreach (var primitiveEvent in primitiveEvents)
        {
            await handle(primitiveEvent);
        }
    }

    public async Task AcknowledgeAsync(IMiddlewareContext<EventProcessingState> context, CancellationToken cancellationToken = default)
    {
        var projectionEvent = Guard.AgainstNull(Guard.AgainstNull(context).State.ProjectionEvent);

        await _lock.WaitAsync(cancellationToken);

        try
        {
            var projectionExecutionContext = _projectionExecutionContexts.First(item => item.Projection.Name.Equals(projectionEvent.Projection.Name));

            await projectionExecutionContext.Lock.WaitAsync(cancellationToken);

            try
            {
                projectionExecutionContext.RemovePrimitiveEvent(projectionEvent.PrimitiveEvent);
            }
            finally
            {
                projectionExecutionContext.Lock.Release();
            }
        }
        finally
        {
            _lock.Release();
        }

        projectionEvent.Projection.Commit(projectionEvent.PrimitiveEvent.SequenceNumber!.Value);

        await Task.CompletedTask;
    }

    private async Task GetProjectionJournalAsync(ProjectionExecutionContext projectionExecutionContext)
    {
        // This would get the next batch of primitive event details for the service te return.
        // Include only event types that are handled in this process (IProjectionConfiguration).
        // Once entire batch has completed, update the sequence number for the projections.
        // This is a naive implementation and should be replaced with a more efficient one in actual implementations.

        if (!projectionExecutionContext.IsEmpty)
        {
            return;
        }

        foreach (var primitiveEvent in (await _primitiveEventStore.GetCommittedPrimitiveEventsAsync(projectionExecutionContext.Projection.SequenceNumber + 1)).OrderBy(item => item.SequenceNumber))
        {
            var index = Math.Abs((primitiveEvent.CorrelationId ?? primitiveEvent.Id).GetHashCode()) % _managedThreadIds.Length;
            var managedThreadId = _managedThreadIds[index];

            _logger.LogDebug($"[{primitiveEvent.Id}] : hash = {primitiveEvent.Id.GetHashCode()} / index = {index} / managed thread id = {managedThreadId}");

            projectionExecutionContext.AddPrimitiveEvent(primitiveEvent, managedThreadId);
        }
    }

    public async Task RegisterProcessorThreadsAsync(IProcessorThreadPool processorThreadPool, CancellationToken cancellationToken = default)
    {
        Guard.AgainstNull(processorThreadPool);

        await _lock.WaitAsync(cancellationToken);

        try
        {
            foreach (var projectionConfiguration in _eventProcessorConfiguration.Projections)
            {
                _projectionExecutionContexts.Add(new(new(projectionConfiguration.Name, 0), _recallOptions.EventProcessing.ProjectionProcessorIdleDurations.Count > 0 ? _recallOptions.EventProcessing.ProjectionProcessorIdleDurations : EventProcessingOptions.DefaultProjectionProcessorIdleDurations));
            }

            _managedThreadIds = processorThreadPool.ProcessorThreads.Select(item => item.ManagedThreadId).ToArray();
        }
        finally
        {
            _lock.Release();
        }
    }

    private class ProjectionExecutionContext(Projection projection, IEnumerable<TimeSpan> backoffDurations)
    {
        private readonly TimeSpan[] _durations = Guard.AgainstEmpty(backoffDurations).ToArray();

        private readonly Dictionary<int, List<PrimitiveEvent>> _threadPrimitiveEvents = [];
        private DateTimeOffset _backoffTillDate = DateTimeOffset.MinValue;
        private int _durationIndex;

        public bool IsEmpty => _threadPrimitiveEvents.Values.All(list => list.Count == 0);
        public SemaphoreSlim Lock { get; } = new(1, 1);

        public Projection Projection { get; } = projection;

        public void AddPrimitiveEvent(PrimitiveEvent primitiveEvent, int managedThreadId)
        {
            if (Lock.CurrentCount > 0)
            {
                throw new ApplicationException($"Lock required before invoking '{nameof(AddPrimitiveEvent)}'.");
            }

            if (!_threadPrimitiveEvents.TryGetValue(managedThreadId, out var primitiveEvents))
            {
                primitiveEvents = [];

                _threadPrimitiveEvents.Add(managedThreadId, primitiveEvents);
            }

            primitiveEvents.Add(Guard.AgainstNull(primitiveEvent));
        }

        public void Backoff(DateTimeOffset? deferredUntil = null)
        {
            if (deferredUntil.HasValue)
            {
                _backoffTillDate = deferredUntil.Value;
                return;
            }

            if (_durationIndex >= _durations.Length)
            {
                _durationIndex = _durations.Length - 1;
            }

            _backoffTillDate = DateTimeOffset.UtcNow.Add(_durations[_durationIndex++]);
        }

        public bool IsBackingOff()
        {
            return _backoffTillDate > DateTimeOffset.UtcNow;
        }

        public void RemovePrimitiveEvent(PrimitiveEvent primitiveEvent)
        {
            if (Lock.CurrentCount > 0)
            {
                throw new ApplicationException($"Lock required before invoking '{nameof(RemovePrimitiveEvent)}'.");
            }

            foreach (var list in _threadPrimitiveEvents.Values)
            {
                list.RemoveAll(e => e.SequenceNumber == primitiveEvent.SequenceNumber);
            }
        }

        public void Resume()
        {
            _backoffTillDate = DateTimeOffset.MinValue;
            _durationIndex = 0;
        }

        public PrimitiveEvent? RetrievePrimitiveEvent(int managedThreadId)
        {
            if (Lock.CurrentCount > 0)
            {
                throw new ApplicationException($"Lock required before invoking '{nameof(RetrievePrimitiveEvent)}'.");
            }

            if (!_threadPrimitiveEvents.TryGetValue(managedThreadId, out var primitiveEvents))
            {
                primitiveEvents = [];

                _threadPrimitiveEvents.Add(managedThreadId, primitiveEvents);
            }

            return primitiveEvents.OrderBy(item => item.SequenceNumber).FirstOrDefault();
        }
    }
}