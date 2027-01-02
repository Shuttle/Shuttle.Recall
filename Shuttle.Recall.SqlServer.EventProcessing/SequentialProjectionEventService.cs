using System.Data;
using System.Transactions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Shuttle.Contract;
using Shuttle.Middleware;
using Shuttle.Recall.SqlServer.Storage;
using IsolationLevel = System.Data.IsolationLevel;

namespace Shuttle.Recall.SqlServer.EventProcessing;

public class SequentialProjectionEventService(IOptions<RecallOptions> recallOptions, IOptions<SqlServerStorageOptions> sqlServerStorageOptions, IOptions<SqlServerEventProcessingOptions> sqlServerEventProcessingOptions, ISqlServerStorageSchemaAccessor schemaAccessor, ISequentialProjectionEventServiceContext sequentialProjectionEventServiceContext, SqlServerStorageDbContext sqlServerStorageDbContext, SqlServerEventProcessingDbContext sqlServerEventProcessingDbContext, IProjectionRepository projectionRepository, IProjectionQuery projectionQuery, IProjectionEligibilityQuery projectionEligibilityQuery, IPrimitiveEventQuery primitiveEventQuery, IImmediateProjectionEventRepository immediateProjectionEventRepository)
    : IProjectionEventService
{
    private readonly HashSet<string> _immediateProjectionNames = [];
    private readonly IImmediateProjectionEventRepository _immediateProjectionEventRepository = Guard.AgainstNull(immediateProjectionEventRepository);
    private readonly IPrimitiveEventQuery _primitiveEventQuery = Guard.AgainstNull(primitiveEventQuery);
    private readonly IProjectionEligibilityQuery _projectionEligibilityQuery = Guard.AgainstNull(projectionEligibilityQuery);
    private readonly IProjectionQuery _projectionQuery = Guard.AgainstNull(projectionQuery);
    private readonly IProjectionRepository _projectionRepository = Guard.AgainstNull(projectionRepository);
    private readonly RecallOptions _recallOptions = Guard.AgainstNull(Guard.AgainstNull(recallOptions).Value);
    private readonly ISequentialProjectionEventServiceContext _sequentialProjectionEventServiceContext = Guard.AgainstNull(sequentialProjectionEventServiceContext);
    private readonly SqlServerEventProcessingDbContext _sqlServerEventProcessingDbContext = Guard.AgainstNull(sqlServerEventProcessingDbContext);
    private readonly SqlServerStorageDbContext _sqlServerStorageDbContext = Guard.AgainstNull(sqlServerStorageDbContext);
    private IDbContextTransaction? _transaction;

    public async Task AcknowledgeAsync(IMiddlewareContext<EventProcessingState> context, CancellationToken cancellationToken = default)
    {
        var projectionEvent = Guard.AgainstNull(Guard.AgainstNull(context).State.ProjectionEvent);

        await _recallOptions.Operation.InvokeAsync(new($"[SequentialProjectionService.Acknowledge/Starting] : projection = '{projectionEvent.Projection.Name}' / sequence number = {projectionEvent.PrimitiveEvent.SequenceNumber}"), cancellationToken);

        await _projectionRepository.SaveAsync(projectionEvent.Projection, cancellationToken);

        if (projectionEvent.AlreadyHandled)
        {
            await _immediateProjectionEventRepository.RemoveAsync(projectionEvent.Projection.Name, projectionEvent.PrimitiveEvent.EventId, cancellationToken);
        }

        if (_transaction != null)
        {
            await _transaction.CommitAsync(CancellationToken.None);
            await _transaction.DisposeAsync();
        }

        await _recallOptions.Operation.InvokeAsync(new($"[SequentialProjectionService.Acknowledge/Completed] : projection = '{projectionEvent.Projection.Name}' / sequence number = {projectionEvent.PrimitiveEvent.SequenceNumber}"), cancellationToken);
    }

    public async Task<ProjectionEvent?> RetrieveAsync(IMiddlewareContext<EventProcessingState> context, CancellationToken cancellationToken = default)
    {
        await _recallOptions.Operation.InvokeAsync(new("[SequentialProjectionService.Retrieve/Starting]"), cancellationToken);

        // Cheap, non-transactional pre-check: on an idle pass (the common case) this avoids opening a transaction
        // and running the locking claim query in `GetPendingAsync` on every single poll.
        if (!await _projectionEligibilityQuery.HasEligibleProjectionAsync(cancellationToken))
        {
            await _recallOptions.Operation.InvokeAsync(new("[SequentialProjectionService.Retrieve/Completed] : projection = <null>"), cancellationToken);
            return null;
        }

        _transaction = await _sqlServerEventProcessingDbContext.Database.BeginTransactionAsync(cancellationToken);
        await _sqlServerStorageDbContext.Database.UseTransactionAsync(_transaction.GetDbTransaction(), cancellationToken);

        var projection = await _projectionQuery.GetPendingAsync(cancellationToken);

        if (projection == null)
        {
            // Lost the race for the eligible projection found above (another thread/process claimed it between
            // the pre-check and this attempt) — nothing was written, but close the transaction deterministically
            // rather than leaving it for the DbContext's disposal to abandon implicitly.
            await _recallOptions.Operation.InvokeAsync(new("[SequentialProjectionService.Retrieve/Completed] : projection = <null>"), cancellationToken);
            await RollbackTransactionAsync(cancellationToken);
            return null;
        }

        var nextSequenceNumber = projection.SequenceNumber + 1;

        var primitiveEvent = await _sequentialProjectionEventServiceContext.RetrievePrimitiveEventAsync(_primitiveEventQuery, nextSequenceNumber, cancellationToken);

        await _recallOptions.Operation.InvokeAsync(new($"[SequentialProjectionService.Retrieve/Completed] : projection = '{projection.Name}' / sequence number = {primitiveEvent?.SequenceNumber.ToString() ?? "<null>"}"), cancellationToken);

        if (primitiveEvent == null)
        {
            // The projection was claimed (its `LockedAt` was set) but there is no next event for it yet — roll
            // that claim back immediately instead of leaving it to the DbContext's disposal, so other threads
            // stop skipping past this row (via `READPAST`) sooner rather than waiting out `ProjectionLockTimeout`.
            await RollbackTransactionAsync(cancellationToken);
            return null;
        }

        var alreadyHandled = await _immediateProjectionEventRepository.ContainsAsync(projection.Name, primitiveEvent.EventId, cancellationToken);

        return new(new(projection.Name, projection.SequenceNumber, projection.FailureCount, failureMessage: projection.FailureMessage), primitiveEvent, alreadyHandled);
    }

    public async Task HandleImmediatelyAsync(string projectionName, IReadOnlyCollection<PrimitiveEvent> primitiveEvents, Func<PrimitiveEvent, Task<bool>> handle, CancellationToken cancellationToken = default)
    {
        Guard.AgainstEmpty(projectionName);
        Guard.AgainstNull(primitiveEvents);
        Guard.AgainstNull(handle);

        if (primitiveEvents.Count == 0)
        {
            return;
        }

        // Events saved in a transaction only become visible to the background processing once they, and the record that they
        // have been handled, are committed.  Waiting for a lock here could also block a background transaction that in turn
        // waits for this one.  A handler that saves events for its own projection already has the lock.
        if (Transaction.Current != null || _sqlServerStorageDbContext.Database.CurrentTransaction != null || !_immediateProjectionNames.Add(projectionName))
        {
            await HandleAsync(primitiveEvents);

            return;
        }

        try
        {
            // A separate connection is used so that the work of the handlers does not become part of this transaction.
            await using var connection = new SqlConnection(sqlServerStorageOptions.Value.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

            var processedVersions = await LockProjectionAsync(connection, transaction, projectionName, primitiveEvents, cancellationToken);

            await HandleAsync(primitiveEvents.Where(item => !processedVersions.Contains(item.Version)));
        }
        finally
        {
            _immediateProjectionNames.Remove(projectionName);
        }

        return;

        async Task HandleAsync(IEnumerable<PrimitiveEvent> items)
        {
            foreach (var primitiveEvent in items)
            {
                if (await handle(primitiveEvent))
                {
                    await _immediateProjectionEventRepository.SaveAsync(projectionName, primitiveEvent.EventId, cancellationToken);
                }
            }
        }
    }

    /// <summary>
    ///     Locks the row of the projection for the duration of the transaction, as `IProjectionQuery.GetPendingAsync` does for
    ///     the background processing, which skips a locked projection.  Returns the versions of the given events that the
    ///     background processing has already moved past.
    /// </summary>
    private async Task<HashSet<int>> LockProjectionAsync(SqlConnection connection, SqlTransaction transaction, string projectionName, IReadOnlyCollection<PrimitiveEvent> primitiveEvents, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();

        command.Transaction = transaction;
        command.CommandTimeout = (int)Math.Ceiling(sqlServerEventProcessingOptions.Value.ImmediateConsistencyLockTimeout.TotalSeconds + sqlServerStorageOptions.Value.CommandTimeout.TotalSeconds);
        command.CommandText = $@"
SET LOCK_TIMEOUT {(int)sqlServerEventProcessingOptions.Value.ImmediateConsistencyLockTimeout.TotalMilliseconds};

DECLARE @SequenceNumber BIGINT;

SELECT
    @SequenceNumber = [SequenceNumber]
FROM
    [{schemaAccessor.Schema}].[Projection] WITH (UPDLOCK, ROWLOCK)
WHERE
    [Name] = @Name;

SELECT
    [Version]
FROM
    [{schemaAccessor.Schema}].[PrimitiveEvent]
WHERE
    [Id] = @Id
AND
    [Version] BETWEEN @VersionStart AND @VersionEnd
AND
    [SequenceNumber] <= @SequenceNumber;
";

        command.Parameters.Add(new SqlParameter("@Name", SqlDbType.NVarChar, 650) { Value = projectionName });
        command.Parameters.Add(new SqlParameter("@Id", primitiveEvents.First().Id));
        command.Parameters.Add(new SqlParameter("@VersionStart", primitiveEvents.Min(item => item.Version)));
        command.Parameters.Add(new SqlParameter("@VersionEnd", primitiveEvents.Max(item => item.Version)));

        var result = new HashSet<int>();

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(reader.GetInt32(0));
        }

        return result;
    }

    public async Task DeferAsync(IMiddlewareContext<EventProcessingState> context, CancellationToken cancellationToken = default)
    {
        var projectionEvent = Guard.AgainstNull(Guard.AgainstNull(context).State.ProjectionEvent);
        var deferredUntil = context.State.DeferredUntil;

        if (!deferredUntil.HasValue)
        {
            return;
        }

        await _projectionRepository.SaveAsync(projectionEvent.Projection.Defer(deferredUntil.Value), cancellationToken);

        if (_transaction != null)
        {
            await _transaction.CommitAsync(CancellationToken.None);
            await _transaction.DisposeAsync();
        }
    }

    public async Task EventProcessingFailedAsync(IMiddlewareContext<EventProcessingState> context, Exception exception, CancellationToken cancellationToken = default)
    {
        await RollbackTransactionAsync(CancellationToken.None);

        var projectionEvent = Guard.AgainstNull(context).State.ProjectionEvent;

        if (projectionEvent == null)
        {
            return;
        }

        projectionEvent.Projection.Failed(Guard.AgainstNull(exception).AllMessages());

        var delay = GetFailureDuration(_recallOptions.EventProcessing.ProjectionProcessorFailureDurations, projectionEvent.Projection.FailureCount);

        await _projectionRepository.SaveAsync(projectionEvent.Projection.Defer(DateTimeOffset.UtcNow.Add(delay)), CancellationToken.None);
    }

    private static TimeSpan GetFailureDuration(IReadOnlyList<TimeSpan> durations, int failureCount)
    {
        if (durations.Count == 0)
        {
            return TimeSpan.FromSeconds(15);
        }

        var index = Math.Min(failureCount - 1, durations.Count - 1);

        return durations[Math.Max(index, 0)];
    }

    private async Task RollbackTransactionAsync(CancellationToken cancellationToken)
    {
        if (_transaction == null)
        {
            return;
        }

        await _transaction.RollbackAsync(cancellationToken);
        await _transaction.DisposeAsync();

        _transaction = null;
    }
}