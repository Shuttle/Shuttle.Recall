namespace Shuttle.Recall;

public interface IProjectionQuery
{
    ValueTask<Query.Projection?> GetPendingAsync(CancellationToken cancellationToken = default);
    ValueTask<bool> HasPendingProjectionsAsync(long sequenceNumber, CancellationToken cancellationToken = default);
    ValueTask<IEnumerable<Query.Projection>> SearchAsync(Query.Projection.Specification specification, CancellationToken cancellationToken = default);
}