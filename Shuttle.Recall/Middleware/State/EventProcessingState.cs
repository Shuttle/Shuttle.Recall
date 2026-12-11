using Shuttle.Contract;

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
    public EventEnvelope? EventEnvelope { get; private set; }
    public DomainEvent? DomainEvent { get; private set; }

    /// <summary>
    ///     Set when the event handler deferred the event (see `Defer`).
    /// </summary>
    public DateTimeOffset? DeferredUntil { get; private set; }

    public bool HasBeenDeferred => DeferredUntil.HasValue;

    /// <summary>
    ///     Whether a projection event has been retrieved.
    /// </summary>
    public bool WorkPerformed => ProjectionEvent != null;

    /// <summary>
    ///     Marks the event to be processed again once the given date has passed.
    /// </summary>
    public void Defer(DateTimeOffset deferredUntil)
    {
        DeferredUntil = deferredUntil;
    }

    /// <summary>
    ///     Sets the `EventEnvelope` of the projection event along with the domain event that it contains.
    /// </summary>
    public void SetEvent(EventEnvelope eventEnvelope, DomainEvent domainEvent)
    {
        EventEnvelope = Guard.AgainstNull(eventEnvelope);
        DomainEvent = Guard.AgainstNull(domainEvent);
    }
}
