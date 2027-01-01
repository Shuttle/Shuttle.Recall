namespace Shuttle.Recall;

public interface IPrimitiveEventRepository
{
    Task<IEnumerable<PrimitiveEvent>> GetAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Permanently removes the primitive events that match the specification, along with any unique keys of the aggregates
    ///     that no longer have any events.  Projections are not changed; since the sequence numbers of the most recent events
    ///     may be used again once removed, use `IProjectionRepository.RewindAsync` in the
    ///     same transaction to move back the projections that have processed them.
    /// </summary>
    /// <remarks>
    ///     The unique keys of an aggregate that still has events are not changed, even when the event that relates to a key
    ///     is removed, e.g. the key contains the new name after the event that changed the name has been removed.
    /// </remarks>
    /// <returns>The number of primitive events that were removed.</returns>
    Task<int> RemoveAsync(Query.PrimitiveEvent.Specification specification, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Replaces the `EventEnvelope` of primitive events that have already been saved.  This changes history and should
    ///     only be
    ///     used deliberately, e.g. to encrypt or remove personal data.
    ///     Each primitive event is matched on its `Id`, `Version`, and `EventId`; implementations must throw an
    ///     `InvalidOperationException` when there is no match, and may not change anything other than the `EventEnvelope`.
    ///     Atomicity across the primitive events is only guaranteed when invoked within a transaction.
    /// </summary>
    Task RewriteAsync(IEnumerable<PrimitiveEvent> primitiveEvents, CancellationToken cancellationToken = default);

    Task SaveAsync(IEnumerable<PrimitiveEvent> primitiveEvents, CancellationToken cancellationToken = default);
}