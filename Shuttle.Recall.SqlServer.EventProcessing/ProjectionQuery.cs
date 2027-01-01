using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Shuttle.Recall.SqlServer.Storage;

namespace Shuttle.Recall.SqlServer.EventProcessing;

public class ProjectionQuery(IOptions<RecallOptions> recallOptions, ISqlServerStorageSchemaAccessor schemaAccessor, IOptions<SqlServerEventProcessingOptions> sqlServerEventProcessingOptions, SqlServerEventProcessingDbContext dbContext)
    : IProjectionQuery, IProjectionEligibilityQuery
{
    private static readonly string ResourceName = typeof(ProjectionQuery).FullName ?? nameof(ProjectionQuery);

    public async ValueTask<bool> HasEligibleProjectionAsync(CancellationToken cancellationToken = default)
    {
        var connection = dbContext.Database.GetDbConnection();

        await using var command = connection.CreateCommand();

        command.Transaction = dbContext.Database.CurrentTransaction?.GetDbTransaction();

        command.CommandText = $@"
IF EXISTS
(
    SELECT
        NULL
    FROM
        [{schemaAccessor.Schema}].[Projection] p
    WHERE
        {(recallOptions.Value.EventProcessing.IncludedProjections.Count > 0
                ? $"p.[Name] IN ({string.Join(',', recallOptions.Value.EventProcessing.IncludedProjections.Select(item => $"'{item}'"))}) AND"
                : string.Empty
            )}
        {(recallOptions.Value.EventProcessing.ExcludedProjections.Count > 0
                ? $"p.[Name] NOT IN ({string.Join(',', recallOptions.Value.EventProcessing.ExcludedProjections.Select(item => $"'{item}'"))}) AND"
                : string.Empty
            )}
        (
            p.[LockedAt] IS NULL
            OR
            p.[LockedAt] < @LockedAtTimeout
        )
        AND
        (
            p.[DeferredUntil] IS NULL
            OR
            p.[DeferredUntil] < @Now
        )
        AND
        p.[SequenceNumber] < ISNULL((SELECT MAX(pe.[SequenceNumber]) FROM [{schemaAccessor.Schema}].[PrimitiveEvent] pe), 0)
)
    SELECT 1
ELSE
    SELECT 0
";

        command.Parameters.Add(new SqlParameter("@LockedAtTimeout", DateTimeOffset.UtcNow.Subtract(sqlServerEventProcessingOptions.Value.ProjectionLockTimeout)));
        command.Parameters.Add(new SqlParameter("@Now", DateTimeOffset.UtcNow));

        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        return (int)(await command.ExecuteScalarAsync(cancellationToken) ?? 0) == 1;
    }

    public async ValueTask<IEnumerable<Query.Projection>> SearchAsync(Query.Projection.Specification specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);

        var connection = dbContext.Database.GetDbConnection();

        await using var command = connection.CreateCommand();

        command.Transaction = dbContext.Database.CurrentTransaction?.GetDbTransaction();

        command.CommandText = $@"
SELECT {(specification.MaximumRows > 0 ? $"TOP {specification.MaximumRows}" : string.Empty)}
    [Name],
    [SequenceNumber],
    [FailureCount],
    [DeferredUntil],
    [FailureMessage]
FROM
    [{schemaAccessor.Schema}].[Projection]
WHERE
    [Name] LIKE '%' + @NameMatch + '%'
AND
(
    @FailureCountStart IS NULL
    OR
    [FailureCount] >= @FailureCountStart
)
AND
(
    @SequenceNumberStart IS NULL
    OR
    [SequenceNumber] >= @SequenceNumberStart
)
AND
(
    @Deferred IS NULL
    OR
    (@Deferred = 1 AND [DeferredUntil] IS NOT NULL)
    OR
    (@Deferred = 0 AND [DeferredUntil] IS NULL)
)
ORDER BY
    [Name]
";

        command.Parameters.Add(new SqlParameter("@NameMatch", specification.NameMatch));
        command.Parameters.Add(new SqlParameter("@FailureCountStart", (object?)specification.FailureCountStart ?? DBNull.Value));
        command.Parameters.Add(new SqlParameter("@SequenceNumberStart", (object?)specification.SequenceNumberStart ?? DBNull.Value));
        command.Parameters.Add(new SqlParameter("@Deferred", (object?)specification.Deferred ?? DBNull.Value));

        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var result = new List<Query.Projection>();

        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(new()
            {
                Name = reader.GetString(0),
                SequenceNumber = reader.GetInt64(1),
                FailureCount = reader.GetInt32(2),
                DeferredUntil = reader.IsDBNull(3) ? null : reader.GetFieldValue<DateTimeOffset>(3),
                FailureMessage = reader.IsDBNull(4) ? null : reader.GetString(4)
            });
        }

        return result;
    }

    public async ValueTask<Query.Projection?> GetPendingAsync(CancellationToken cancellationToken = default)
    {
        await recallOptions.Value.Operation.InvokeAsync(new("[ProjectionQuery.Get/Starting]"), cancellationToken);

        var connection = dbContext.Database.GetDbConnection();

        await using var command = connection.CreateCommand();

        command.Transaction = dbContext.Database.CurrentTransaction?.GetDbTransaction();

        command.CommandText = $@"
EXEC sp_getapplock @Resource = '{ResourceName}', @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 15000;

DECLARE @SequenceNumber BIGINT;
DECLARE @Name VARCHAR(650);
DECLARE @Now DATETIMEOFFSET = SYSDATETIMEOFFSET();
DECLARE @MaximumSequenceNumber BIGINT = ISNULL((SELECT MAX(pe.[SequenceNumber]) FROM [{schemaAccessor.Schema}].[PrimitiveEvent] pe), 0);

;WITH cte AS
(
    SELECT TOP (1)
        p.[SequenceNumber],
        p.[Name],
        p.[LockedAt],
        p.[DeferredUntil],
        p.[FailureCount],
        p.[FailureMessage]
    FROM
        [{schemaAccessor.Schema}].[Projection] p WITH (UPDLOCK, READPAST, ROWLOCK)
    WHERE
        {(recallOptions.Value.EventProcessing.IncludedProjections.Count > 0
                ? $"p.[Name] IN ({string.Join(',', recallOptions.Value.EventProcessing.IncludedProjections.Select(item => $"'{item}'"))}) AND"
                : string.Empty
            )}
        {(recallOptions.Value.EventProcessing.ExcludedProjections.Count > 0
                ? $"p.[Name] NOT IN ({string.Join(',', recallOptions.Value.EventProcessing.ExcludedProjections.Select(item => $"'{item}'"))}) AND"
                : string.Empty
            )}
        (
            p.[LockedAt] IS NULL
            OR
            p.[LockedAt] < @LockedAtTimeout
        )
        AND
        (
            p.[DeferredUntil] IS NULL
            OR
            p.[DeferredUntil] < @Now
        )
        AND
        -- a projection that has caught up has nothing to process; claiming it would only take a turn from one that has
        p.[SequenceNumber] < @MaximumSequenceNumber
    ORDER BY
        -- A non-null (elapsed) `DeferredUntil` only remains on a projection that last deferred or failed, since
        -- claiming clears it and committing saves it as null.  Projections that are progressing are claimed first;
        -- otherwise the lowest projection, repeatedly deferring while it waits on a projection that is further
        -- behind, would be re-claimed on every pass and starve that projection (a livelock).
        CASE WHEN p.[DeferredUntil] IS NULL THEN 0 ELSE 1 END,
        p.[SequenceNumber],
        p.[Name]
)
UPDATE
    cte
SET
    [LockedAt] = @Now,
    [DeferredUntil] = NULL
OUTPUT
    inserted.[Name],
    inserted.[SequenceNumber],
    inserted.[FailureCount],
    inserted.[FailureMessage];

EXEC sp_releaseapplock @Resource = '{ResourceName}', @LockOwner = 'Session';
";

        command.Parameters.Add(new SqlParameter("@LockedAtTimeout", DateTimeOffset.UtcNow.Subtract(sqlServerEventProcessingOptions.Value.ProjectionLockTimeout)));

        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            await recallOptions.Value.Operation.InvokeAsync(new("[ProjectionQuery.Get/Completed] : projection = <null>"), cancellationToken);

            return null;
        }

        var result = new Query.Projection
        {
            Name = reader.GetString(0),
            SequenceNumber = reader.GetInt64(1),
            FailureCount = reader.GetInt32(2),
            FailureMessage = reader.IsDBNull(3) ? null : reader.GetString(3)
        };

        await recallOptions.Value.Operation.InvokeAsync(new($"[ProjectionQuery.Get/Completed] : projection name = '{result.Name}' / sequence number = {result.SequenceNumber}"), cancellationToken);

        return result;
    }

    public async ValueTask<bool> HasPendingProjectionsAsync(long sequenceNumber, CancellationToken cancellationToken = default)
    {
        var connection = dbContext.Database.GetDbConnection();

        await using var command = connection.CreateCommand();

        command.CommandText = @$"
IF EXISTS
(
    SELECT
        NULL
    FROM
        [{schemaAccessor.Schema}].Projection
    WHERE
        SequenceNumber < @SequenceNumber
)
    SELECT 1
ELSE
    SELECT 0
";

        command.Parameters.Add(new SqlParameter("@SequenceNumber", sequenceNumber));

        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        return (int)(await command.ExecuteScalarAsync(cancellationToken) ?? 1) == 1;
    }
}