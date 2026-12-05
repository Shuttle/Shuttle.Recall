namespace Shuttle.Recall;

/// <summary>
///     The state of the `EventProcessingMiddleware`: retrieves the next projection event, handles it, and acknowledges it.
/// </summary>
public class EventProcessingState(int processorThreadManagedThreadId)
{
    /// <summary>
    ///     The managed thread id of the processor thread that is processing the event.
    /// </summary>
    public int ProcessorThreadManagedThreadId { get; } = processorThreadManagedThreadId;

    public ProjectionEvent? ProjectionEvent { get; set; }
    public EventEnvelope? EventEnvelope { get; set; }
    public DomainEvent? DomainEvent { get; set; }

    /// <summary>
    ///     Set when the event handler deferred the event.
    /// </summary>
    public DateTimeOffset? DeferredUntil { get; set; }

    public bool HasBeenDeferred => DeferredUntil.HasValue;

    /// <summary>
    ///     Set once a projection event has been retrieved.
    /// </summary>
    public bool WorkPerformed { get; set; }
}
