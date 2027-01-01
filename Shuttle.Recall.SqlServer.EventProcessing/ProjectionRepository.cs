using System.Data;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Shuttle.Recall.SqlServer.Storage;

namespace Shuttle.Recall.SqlServer.EventProcessing;

[SuppressMessage("Security", "EF1002:Risk of vulnerability to SQL injection", Justification = "Schema and table names are from trusted configuration sources")]
public class ProjectionRepository(ISqlServerStorageSchemaAccessor schemaAccessor, SqlServerEventProcessingDbContext dbContext)
    : IProjectionRepository
{
    public async Task<int> ClearDeferredAsync(IEnumerable<string> names, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(names);

        var parameters = names.Select((name, index) => new SqlParameter($"@Name{index}", name)).ToList();

        return await dbContext.Database.ExecuteSqlRawAsync(@$"
UPDATE
    [{schemaAccessor.Schema}].[Projection]
SET
    [DeferredUntil] = NULL
WHERE
    [DeferredUntil] IS NOT NULL
{(parameters.Count > 0 ? $"AND [Name] IN ({string.Join(", ", parameters.Select(parameter => parameter.ParameterName))})" : string.Empty)}
", parameters, cancellationToken);
    }

    public async Task<Projection> GetAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schemaAccessor);
        ArgumentNullException.ThrowIfNull(dbContext);

        var connection = dbContext.Database.GetDbConnection();

        await using var command = connection.CreateCommand();

        command.CommandText = $@"
IF NOT EXISTS (SELECT NULL FROM [{schemaAccessor.Schema}].[Projection] WHERE [Name] = @Name)
BEGIN
    INSERT INTO [{schemaAccessor.Schema}].[Projection] 
    (
        [Name], 
        [SequenceNumber]
    ) 
    VALUES 
    (
        @Name, 
        0
    )
END

SELECT
    [Name],
    [SequenceNumber],
    [FailureCount],
    [FailureMessage]
FROM
    [{schemaAccessor.Schema}].[Projection]
WHERE
    [Name] = @Name
";

        command.Parameters.Add(new SqlParameter("@Name", name));

        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new ApplicationException(string.Format(Resources.ProjectionException));
        }

        return new(reader.GetString(0), reader.GetInt64(1), reader.GetInt32(2), failureMessage: reader.IsDBNull(3) ? null : reader.GetString(3));
    }

    public async Task<int> ResetAsync(IEnumerable<string> names, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(names);

        var nameParameters = names.Select((name, index) => new SqlParameter($"@Name{index}", name)).ToList();

        if (nameParameters.Count == 0)
        {
            return 0;
        }

        var parameterNames = string.Join(", ", nameParameters.Select(parameter => parameter.ParameterName));
        var projectionsReset = new SqlParameter("@ProjectionsReset", SqlDbType.Int) { Direction = ParameterDirection.Output };

        // the transaction is nested when there already is one, in which case the outer transaction determines the outcome
        await dbContext.Database.ExecuteSqlRawAsync(@$"
SET XACT_ABORT ON;

BEGIN TRANSACTION;

UPDATE
    [{schemaAccessor.Schema}].[Projection]
SET
    [SequenceNumber] = 0,
    [FailureCount] = 0,
    [DeferredUntil] = NULL,
    [LockedAt] = NULL,
    [FailureMessage] = NULL
WHERE
    [Name] IN ({parameterNames});

SET @ProjectionsReset = @@ROWCOUNT;

-- events handled immediately would otherwise be skipped when the projection is processed again
IF OBJECT_ID(N'[{schemaAccessor.Schema}].[ImmediateProjectionEvent]', N'U') IS NOT NULL
BEGIN
    DELETE FROM
        [{schemaAccessor.Schema}].[ImmediateProjectionEvent]
    WHERE
        [ProjectionName] IN ({parameterNames});
END

COMMIT TRANSACTION;
", [projectionsReset, .. nameParameters], cancellationToken);

        return (int)projectionsReset.Value;
    }

    public async Task<int> RewindAsync(CancellationToken cancellationToken = default)
    {
        return await dbContext.Database.ExecuteSqlRawAsync(@$"
UPDATE
    p
SET
    [SequenceNumber] = pe.[MaximumSequenceNumber]
FROM
    [{schemaAccessor.Schema}].[Projection] p
CROSS JOIN
    (SELECT ISNULL(MAX([SequenceNumber]), 0) [MaximumSequenceNumber] FROM [{schemaAccessor.Schema}].[PrimitiveEvent]) pe
WHERE
    p.[SequenceNumber] > pe.[MaximumSequenceNumber]
", cancellationToken);
    }

    public async Task SaveAsync(Projection projection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schemaAccessor);
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(projection);

        await dbContext.Database.ExecuteSqlRawAsync(@$"
UPDATE
    [{schemaAccessor.Schema}].[Projection]
SET
    [SequenceNumber] = @SequenceNumber,
    [LockedAt] = NULL,
    [DeferredUntil] = @DeferredUntil,
    [FailureCount] = @FailureCount,
    [FailureMessage] = @FailureMessage
WHERE
    Name = @Name
",
            [
                new SqlParameter("@Name", projection.Name),
                new SqlParameter("@SequenceNumber", projection.SequenceNumber),
                new SqlParameter("@DeferredUntil", (object?)projection.DeferredUntil ?? DBNull.Value),
                new SqlParameter("@FailureCount", projection.FailureCount),
                new SqlParameter("@FailureMessage", (object?)projection.FailureMessage ?? DBNull.Value)
            ],
            cancellationToken);
    }
}