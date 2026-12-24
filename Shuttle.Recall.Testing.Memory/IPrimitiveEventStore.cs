using Shuttle.Recall.Testing.Memory.Fakes;

namespace Shuttle.Recall.Testing.Memory;

public interface IPrimitiveEventStore
{
    ValueTask<long> AddAsync(PrimitiveEventJournal primitiveEventJournal);
    Task<IEnumerable<PrimitiveEvent>> GetAsync(Guid id);
    Task<IEnumerable<PrimitiveEvent>> GetCommittedPrimitiveEventsAsync(long sequenceNumber);
    Task<long> GetMaxSequenceNumberAsync();
    ValueTask<long> GetSequenceNumberAsync(Guid id);
    Task RemoveAggregateAsync(Guid id);
    Task RemoveEventAsync(Guid id, Guid eventId);
    Task RewriteAsync(PrimitiveEvent primitiveEvent);
}