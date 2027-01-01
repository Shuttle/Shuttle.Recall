using System.Transactions;
using Shuttle.Contract;

namespace Shuttle.Recall.Testing.Memory.Fakes;

public class MemoryPrimitiveEventRepository(IPrimitiveEventStore primitiveEventStore) : IPrimitiveEventRepository
{
    private readonly IPrimitiveEventStore _primitiveEventStore = Guard.AgainstNull(primitiveEventStore);


    public async Task<int> RemoveAsync(Query.PrimitiveEvent.Specification specification, CancellationToken cancellationToken = default)
    {
        var result = 0;

        foreach (var id in specification.Ids)
        {
            result += (await GetAsync(id, cancellationToken)).Count();

            await _primitiveEventStore.RemoveAggregateAsync(id);
        }

        return result;
    }

    public async Task RewriteAsync(IEnumerable<PrimitiveEvent> primitiveEvents, CancellationToken cancellationToken = default)
    {
        foreach (var primitiveEvent in primitiveEvents)
        {
            // applied immediately: unlike `SaveAsync`, this does not take part in an ambient transaction
            await _primitiveEventStore.RewriteAsync(primitiveEvent);
        }
    }

    public async Task SaveAsync(IEnumerable<PrimitiveEvent> primitiveEvents, CancellationToken cancellationToken = default)
    {
        var inTransactionScope = Transaction.Current != null;

        var primitiveEventJournals = primitiveEvents.Select(item => new PrimitiveEventJournal(item)).ToList();

        foreach (var primitiveEventJournal in primitiveEventJournals)
        {
            if (!inTransactionScope)
            {
                primitiveEventJournal.Commit();
            }

            await _primitiveEventStore.AddAsync(primitiveEventJournal);
        }

        if (inTransactionScope)
        {
            Transaction.Current!.EnlistVolatile(new PrimitiveEventJournalResourceManager(_primitiveEventStore, primitiveEventJournals), EnlistmentOptions.None);
        }
    }

    public async Task<IEnumerable<PrimitiveEvent>> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _primitiveEventStore.GetAsync(id);
    }
}