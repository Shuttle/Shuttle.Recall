namespace Shuttle.Recall;

/// <summary>
///     Resets projections so that they can be processed again.  An implementation is optional.
/// </summary>
public interface IEventStoreRebuilder
{
    /// <summary>
    ///     Clears the projection tables, and resets the projections, atomically.  No events are removed.
    /// </summary>
    Task<EventStoreRebuildResult> RebuildAsync(EventStoreRebuild rebuild, CancellationToken cancellationToken = default);
}
