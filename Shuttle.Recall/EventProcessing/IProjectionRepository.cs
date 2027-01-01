namespace Shuttle.Recall;

public interface IProjectionRepository
{
    /// <summary>
    ///     Clears the deferral of the projections with the given names, or that of all projections when there are no names.
    /// </summary>
    /// <returns>The number of projections that were deferred.</returns>
    Task<int> ClearDeferredAsync(IEnumerable<string> names, CancellationToken cancellationToken = default);

    Task<Projection> GetAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Resets the projections with the given names so that they are processed from the beginning of the event store.  This
    ///     includes clearing any failure, deferral, and lock, as well as the events that have been handled immediately.  No
    ///     projections are reset when there are no names.
    /// </summary>
    /// <returns>The number of projections that were reset.</returns>
    Task<int> ResetAsync(IEnumerable<string> names, CancellationToken cancellationToken = default);

    Task SaveAsync(Projection projection, CancellationToken cancellationToken = default);
}