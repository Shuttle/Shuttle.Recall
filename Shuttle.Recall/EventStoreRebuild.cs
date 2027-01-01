namespace Shuttle.Recall;

public class EventStoreRebuild
{
    /// <summary>
    ///     The projections that should be reset to start processing from the beginning of the event store.
    /// </summary>
    public IReadOnlyCollection<string> ProjectionNames { get; init; } = [];

    /// <summary>
    ///     The tables, or equivalent structures, populated by projections that should be cleared in the given order.  The names
    ///     have to be from a trusted source.
    /// </summary>
    public IReadOnlyCollection<string> ProjectionTables { get; init; } = [];
}
