using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Shuttle.Recall.SqlServer.Storage;

public class PrimitiveEventQuery(ISqlServerStorageSchemaAccessor schemaAccessor, SqlServerStorageDbContext dbContext, IEventTypeRepository eventTypeRepository)
    : IPrimitiveEventQuery
{
    public async Task<IEnumerable<Query.PrimitiveEvent>> SearchAsync(Query.PrimitiveEvent.Specification specification, CancellationToken cancellationToken = default)
    {
        var eventTypeIds = new List<Guid>();

        foreach (var eventType in specification.EventTypes)
        {
            eventTypeIds.Add(await eventTypeRepository.GetIdAsync(eventType, cancellationToken));
        }

        var connection = dbContext.Database.GetDbConnection();

        await using var command = connection.CreateCommand();

        command.CommandText = $@"
SELECT {(specification.MaximumRows > 0 ? $"TOP {specification.MaximumRows}" : string.Empty)}
	es.[Id],
	es.[Version],
	es.[EventId],
	es.[EventEnvelope],
	es.[SequenceNumber],
	es.[RecordedAt],
	es.[CorrelationId],
	et.[TypeName] EventType
FROM 
	[{schemaAccessor.Schema}].[PrimitiveEvent] es
INNER JOIN
	[{schemaAccessor.Schema}].[EventType] et ON et.Id = es.EventTypeId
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
        : $"AND es.[Version] IN ({string.Join(",", specification.Versions).ToArray()})"
)}
{(
    !specification.HasSequenceNumbers
        ? string.Empty
        : $"AND es.SequenceNumber IN ({string.Join(",", specification.SequenceNumbers)})"
)}
ORDER BY
	es.SequenceNumber
";

        command.Parameters.Add(new SqlParameter("@SequenceNumberStart", specification.SequenceNumberStart));
        command.Parameters.Add(new SqlParameter("@SequenceNumberEnd", specification.SequenceNumberEnd));

        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        var result = new List<Query.PrimitiveEvent>();

        var currentTransaction = dbContext.Database.CurrentTransaction;

        if (currentTransaction != null)
        {
            command.Transaction = currentTransaction.GetDbTransaction();
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(new()
            {
                Id = reader.GetGuid(0),
                Version = reader.GetInt32(1),
                EventId = reader.GetGuid(2),
                EventEnvelope = (byte[])reader[3],
                SequenceNumber = reader.IsDBNull(4) ? null : reader.GetInt64(4),
                RecordedAt = reader.GetFieldValue<DateTimeOffset>(5),
                CorrelationId = reader.IsDBNull(6) ? null : reader.GetGuid(6),
                EventType = reader.GetString(7)
            });
        }

        return result;
    }

    public async Task<long?> GetMaximumSequenceNumberAsync(Query.PrimitiveEvent.Specification specification, CancellationToken cancellationToken = default)
    {
        var connection = dbContext.Database.GetDbConnection();

        await using var command = connection.CreateCommand();

        command.CommandText = $@"
IF EXISTS
(
    SELECT 
        NULL
    FROM 
        [{schemaAccessor.Schema}].[PrimitiveEvent]
    WHERE 
        SequenceNumber IS NULL
)
BEGIN
    SELECT CAST(NULL AS bigint) AS MaxSequenceNumber;
END
ELSE
BEGIN
    SELECT TOP (1) 
        SequenceNumber AS MaxSequenceNumber
    FROM 
        [{schemaAccessor.Schema}].[PrimitiveEvent]
    WHERE 
        SequenceNumber IS NOT NULL
    ORDER BY 
        SequenceNumber DESC;
END
";

        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        // a NULL scalar is returned as DBNull.Value, which cannot be cast to long?
        return await command.ExecuteScalarAsync(cancellationToken) as long?;
    }
}