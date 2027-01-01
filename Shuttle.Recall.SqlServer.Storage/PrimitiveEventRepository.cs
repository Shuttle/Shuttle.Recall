using System.Data;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Shuttle.Recall.SqlServer.Storage;

[SuppressMessage("Security", "EF1002:Risk of vulnerability to SQL injection", Justification = "Schema and table names are from trusted configuration sources")]
public class PrimitiveEventRepository(ISqlServerStorageSchemaAccessor schemaAccessor, SqlServerStorageDbContext dbContext, IEventTypeRepository eventTypeRepository)
    : IPrimitiveEventRepository
{
    public async Task<IEnumerable<PrimitiveEvent>> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var connection = dbContext.Database.GetDbConnection();

        await using var command = connection.CreateCommand();

        command.CommandText = $@"
SELECT 
    pe.Id, 
    pe.Version, 
    pe.EventId, 
    pe.EventEnvelope, 
    pe.SequenceNumber, 
    pe.RecordedAt, 
    pe.CorrelationId, 
    et.TypeName
FROM 
    [{schemaAccessor.Schema}].[PrimitiveEvent] pe
INNER JOIN 
    [{schemaAccessor.Schema}].[EventType] et ON pe.EventTypeId = et.Id
WHERE 
    pe.Id = @Id
ORDER BY 
    pe.Version ASC
";

        command.Parameters.Add(new SqlParameter("@Id", id));

        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        var result = new List<PrimitiveEvent>();

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(new(reader.GetGuid(0), reader.GetGuid(2), reader.GetInt32(1), reader.GetString(7), (byte[])reader[3], reader.GetFieldValue<DateTimeOffset>(5), reader.IsDBNull(6) ? null : reader.GetGuid(6), reader.IsDBNull(4) ? null : reader.GetInt64(4)));
        }

        return result;
    }

    public async Task<int> RemoveAsync(Query.PrimitiveEvent.Specification specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);

        var eventTypeIds = new List<Guid>();

        foreach (var eventType in specification.EventTypes)
        {
            eventTypeIds.Add(await eventTypeRepository.GetIdAsync(eventType, cancellationToken));
        }

        var eventsRemoved = new SqlParameter("@EventsRemoved", SqlDbType.Int) { Direction = ParameterDirection.Output };

        // the transaction is nested when there already is one, in which case the outer transaction determines the outcome
        await dbContext.Database.ExecuteSqlRawAsync(@$"
SET XACT_ABORT ON;

DECLARE @Removed TABLE ([Id] UNIQUEIDENTIFIER NOT NULL);

BEGIN TRANSACTION;

DELETE
    es
OUTPUT
    DELETED.[Id] INTO @Removed
FROM 
	[{schemaAccessor.Schema}].[PrimitiveEvent] es
WHERE 
(
    @SequenceNumberStart = 0
    OR
	es.SequenceNumber >= @SequenceNumberStart
)
AND
(
    @SequenceNumberEnd = 0
    OR
	es.SequenceNumber <= @SequenceNumberEnd
)
{(
    !eventTypeIds.Any()
        ? string.Empty
        : $"AND es.EventTypeId IN ({string.Join(",", eventTypeIds.Select(id => string.Concat("'", id, "'")).ToArray())})"
)}
{(
    !specification.HasIds
        ? string.Empty
        : $"AND es.Id IN ({string.Join(",", specification.Ids.Select(id => string.Concat("'", id, "'")).ToArray())})"
)}
{(
    !specification.HasVersions
        ? string.Empty
        : $"AND es.[Version] IN ({string.Join(",", specification.Versions)})"
)}
{(
    !specification.HasSequenceNumbers
        ? string.Empty
        : $"AND es.SequenceNumber IN ({string.Join(",", specification.SequenceNumbers)})"
)};

SET @EventsRemoved = @@ROWCOUNT;

-- unique keys belonging to aggregates that no longer have any events are released
DELETE
    ik
FROM
    [{schemaAccessor.Schema}].[IdKey] ik
WHERE
    ik.[Id] IN (SELECT [Id] FROM @Removed)
AND
    NOT EXISTS (SELECT NULL FROM [{schemaAccessor.Schema}].[PrimitiveEvent] pe WITH (HOLDLOCK) WHERE pe.[Id] = ik.[Id]);

COMMIT TRANSACTION;
",
            [
                eventsRemoved,
                new SqlParameter("@SequenceNumberStart", specification.SequenceNumberStart),
                new SqlParameter("@SequenceNumberEnd", specification.SequenceNumberEnd)
            ],
            cancellationToken
        );

        return (int)eventsRemoved.Value;
    }

    public async Task RewriteAsync(IEnumerable<PrimitiveEvent> primitiveEvents, CancellationToken cancellationToken = default)
    {
        foreach (var primitiveEvent in primitiveEvents)
        {
            var rowsAffected = await dbContext.Database.ExecuteSqlRawAsync(@$"
UPDATE 
    [{schemaAccessor.Schema}].[PrimitiveEvent]
SET
    EventEnvelope = @EventEnvelope
WHERE
    Id = @Id
AND
    [Version] = @Version
AND
    EventId = @EventId
",
                [
                    new SqlParameter("@Id", primitiveEvent.Id),
                    new SqlParameter("@Version", primitiveEvent.Version),
                    new SqlParameter("@EventId", primitiveEvent.EventId),
                    new SqlParameter("@EventEnvelope", primitiveEvent.EventEnvelope)
                ],
                cancellationToken
            );

            if (rowsAffected == 0)
            {
                throw new InvalidOperationException(string.Format(Recall.Resources.PrimitiveEventRewriteException, primitiveEvent.Id, primitiveEvent.Version, primitiveEvent.EventId));
            }
        }
    }

    public async Task SaveAsync(IEnumerable<PrimitiveEvent> primitiveEvents, CancellationToken cancellationToken = default)
    {
        foreach (var primitiveEvent in primitiveEvents)
        {
            var eventTypeId = await eventTypeRepository.GetIdAsync(primitiveEvent.EventType, cancellationToken).ConfigureAwait(false);

            await dbContext.Database.ExecuteSqlRawAsync(@$"
INSERT INTO [{schemaAccessor.Schema}].[PrimitiveEvent] 
(
    Id, 
    Version, 
    EventEnvelope, 
    EventId, 
    EventTypeId, 
    SequenceNumber, 
    RecordedAt, 
    CorrelationId
)
VALUES 
(
    @Id, 
    @Version, 
    @EventEnvelope, 
    @EventId, 
    @EventTypeId, 
    @SequenceNumber, 
    @RecordedAt, 
    @CorrelationId
)",
                [
                    new SqlParameter("@Id", primitiveEvent.Id),
                    new SqlParameter("@Version", primitiveEvent.Version),
                    new SqlParameter("@EventEnvelope", primitiveEvent.EventEnvelope),
                    new SqlParameter("@EventId", primitiveEvent.EventId),
                    new SqlParameter("@EventTypeId", eventTypeId),
                    new SqlParameter("@SequenceNumber", (object?)primitiveEvent.SequenceNumber ?? DBNull.Value),
                    new SqlParameter("@RecordedAt", primitiveEvent.RecordedAt),
                    new SqlParameter("@CorrelationId", (object?)primitiveEvent.CorrelationId ?? DBNull.Value)
                ],
                cancellationToken
            );
        }
    }
}